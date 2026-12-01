using System.Globalization;
using System.Text;
using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.MappingDto;
using Erp.Modules.Accounting.Repositories;

namespace Erp.Modules.Accounting.Services
{
    public interface IAccountService
    {
        Task<List<AccountNodeDto>> GetTreeAsync(bool includeInactive = true);
        Task<List<AccountNodeDto>> GetFlatAsync();
        Task<AccountSaveDto?> GetForEditAsync(int id);
        Task<string> SuggestNextCodeAsync(int? parentId);
        Task<int> CreateAsync(AccountSaveDto dto);
        Task UpdateAsync(AccountSaveDto dto);
        Task MoveAsync(int id, int newParentId);
        Task DeactivateAsync(int id);
        Task ActivateAsync(int id);
        Task DeleteAsync(int id);
        /// <summary>Fills an empty chart (only the five roots) with the standard template. Returns the number of accounts created.</summary>
        Task<int> ApplyTemplateAsync(string template);
        Task<string> ExportCsvAsync();
        Task<ImportResultDto> ImportCsvAsync(string csv);
    }

    public class AccountService : IAccountService
    {
        private const string Entity = "Account";
        private readonly IAccountingUnitOfWork _uow;
        private readonly IAccountingUserContext _user;
        private readonly IAuditService _audit;

        public AccountService(IAccountingUnitOfWork uow, IAccountingUserContext user, IAuditService audit)
        {
            _uow = uow;
            _user = user;
            _audit = audit;
        }

        public async Task<List<AccountNodeDto>> GetTreeAsync(bool includeInactive = true)
        {
            var accounts = await _uow.Accounts.ListAsync(_user.CompanyId);
            if (!includeInactive) accounts = accounts.Where(a => a.IsActive).ToList();

            var nodes = accounts.OrderBy(a => a.Code, StringComparer.Ordinal).Select(a => a.ToNodeDto()).ToDictionary(n => n.Id);
            var roots = new List<AccountNodeDto>();
            foreach (var node in nodes.Values.OrderBy(n => n.Code, StringComparer.Ordinal))
            {
                if (node.ParentId is int pid && nodes.TryGetValue(pid, out var parent)) parent.Children.Add(node);
                else roots.Add(node);
            }
            return roots;
        }

        public async Task<List<AccountNodeDto>> GetFlatAsync()
        {
            var accounts = await _uow.Accounts.ListAsync(_user.CompanyId);
            return accounts.OrderBy(a => a.Code, StringComparer.Ordinal).Select(a => a.ToNodeDto()).ToList();
        }

        public async Task<AccountSaveDto?> GetForEditAsync(int id)
        {
            var account = await _uow.Accounts.GetAsync(id, _user.CompanyId);
            return account?.ToSaveDto();
        }

        public async Task<string> SuggestNextCodeAsync(int? parentId)
        {
            var all = await _uow.Accounts.ListAsync(_user.CompanyId);
            var parent = parentId is null ? null : all.FirstOrDefault(a => a.Id == parentId);
            if (parentId is not null && parent is null) throw new AccountingDomainException("Parent account not found.");
            return AccountCodePolicy.SuggestNext(parent, all.Where(a => a.ParentId == parentId).Select(a => a.Code));
        }

        public async Task<int> ApplyTemplateAsync(string template)
        {
            _user.Require(Erp.Modules.Accounting.Security.AccountingPermissions.AccountManage);
            if (template != ChartTemplates.Bangladesh) throw new AccountingDomainException("Unknown chart template.");
            var accounts = await _uow.Accounts.ListAsync(_user.CompanyId);
            if (accounts.Any(a => a.Level > 1))
                throw new AccountingDomainException("The chart already has accounts. A template can only be loaded into an empty chart.");
            var roots = accounts.Where(a => a.Level == 1).ToDictionary(a => a.AccountType);

            var created = ChartTemplates.Build(roots);
            foreach (var a in created) { a.CreatedBy = _user.UserName; await _uow.Accounts.AddAsync(a); }
            await _uow.SaveChangesAsync();
            await _audit.LogAsync("ApplyTemplate", Entity, template, after: new { Accounts = created.Count });
            await _uow.SaveChangesAsync();
            return created.Count;
        }

        public async Task<int> CreateAsync(AccountSaveDto dto)
        {
            if (dto.ParentId is null) throw new AccountingDomainException("Choose a parent account. The five root accounts are fixed.");
            var parent = await _uow.Accounts.GetAsync(dto.ParentId.Value, _user.CompanyId)
                         ?? throw new AccountingDomainException("Parent account not found.");
            await EnsureCodeFreeAsync(dto.Code, null);

            var account = Account.CreateChild(parent, dto.Code, dto.Name, dto.IsGroup, dto.NameBn);
            ApplyOptional(account, dto);
            account.CreatedBy = _user.UserName;

            await _uow.Accounts.AddAsync(account);
            await _uow.SaveChangesAsync(); // need the generated Id for the audit row
            await _audit.LogAsync("Create", Entity, account.Id, after: account.ToSaveDto());
            await _uow.SaveChangesAsync();
            return account.Id;
        }

        public async Task UpdateAsync(AccountSaveDto dto)
        {
            var account = await _uow.Accounts.GetAsync(dto.Id, _user.CompanyId) ?? throw new AccountingDomainException("Account not found.");
            var before = account.ToSaveDto();

            if (account.IsSystem && (dto.Code.Trim() != account.Code || dto.IsGroup != account.IsGroup))
                throw new AccountingDomainException("The code and group status of root accounts cannot be changed.");
            await EnsureCodeFreeAsync(dto.Code, account.Id);

            var hasChildren = (await _uow.Accounts.ListAsync(_user.CompanyId)).Any(a => a.ParentId == account.Id);
            account.ChangeGroupFlag(dto.IsGroup, hasChildren);
            account.UpdateDetails(dto.Code, dto.Name, dto.NameBn, dto.CurrencyCode);
            ApplyOptional(account, dto);
            account.UpdatedBy = _user.UserName;
            account.UpdatedAt = DateTime.UtcNow;

            await _audit.LogAsync("Update", Entity, account.Id, before, account.ToSaveDto());
            await _uow.SaveChangesAsync();
        }

        public async Task MoveAsync(int id, int newParentId)
        {
            var all = await _uow.Accounts.ListAsync(_user.CompanyId);
            var account = all.FirstOrDefault(a => a.Id == id) ?? throw new AccountingDomainException("Account not found.");
            var newParent = all.FirstOrDefault(a => a.Id == newParentId) ?? throw new AccountingDomainException("New parent not found.");
            var before = account.ToSaveDto();

            var subtree = CollectSubtree(all, account);
            var subtreeDepth = subtree.Max(a => a.Level) - account.Level + 1;
            var insideSubtree = subtree.Any(a => a.Id == newParentId);
            account.MoveTo(newParent, insideSubtree, subtreeDepth);

            // Re-level descendants relative to the node's new level.
            RelevelDescendants(all, account);
            account.UpdatedBy = _user.UserName;
            account.UpdatedAt = DateTime.UtcNow;

            await _audit.LogAsync("Move", Entity, account.Id, before, account.ToSaveDto());
            await _uow.SaveChangesAsync();
        }

        public async Task DeactivateAsync(int id)
        {
            var all = await _uow.Accounts.ListAsync(_user.CompanyId);
            var account = all.FirstOrDefault(a => a.Id == id) ?? throw new AccountingDomainException("Account not found.");
            account.Deactivate(all.Any(a => a.ParentId == id && a.IsActive));
            account.UpdatedBy = _user.UserName;
            account.UpdatedAt = DateTime.UtcNow;
            await _audit.LogAsync("Deactivate", Entity, id);
            await _uow.SaveChangesAsync();
        }

        public async Task ActivateAsync(int id)
        {
            var all = await _uow.Accounts.ListAsync(_user.CompanyId);
            var account = all.FirstOrDefault(a => a.Id == id) ?? throw new AccountingDomainException("Account not found.");
            var parentActive = account.ParentId is null || all.First(a => a.Id == account.ParentId).IsActive;
            account.Activate(parentActive);
            account.UpdatedBy = _user.UserName;
            account.UpdatedAt = DateTime.UtcNow;
            await _audit.LogAsync("Activate", Entity, id);
            await _uow.SaveChangesAsync();
        }

        public async Task DeleteAsync(int id)
        {
            var all = await _uow.Accounts.ListAsync(_user.CompanyId);
            var account = all.FirstOrDefault(a => a.Id == id) ?? throw new AccountingDomainException("Account not found.");
            account.EnsureCanDelete(all.Any(a => a.ParentId == id));
            var before = account.ToSaveDto();
            account.IsDeleted = true;
            account.IsActive = false;
            account.UpdatedBy = _user.UserName;
            account.UpdatedAt = DateTime.UtcNow;
            await _audit.LogAsync("Delete", Entity, id, before);
            await _uow.SaveChangesAsync();
        }

        public async Task<string> ExportCsvAsync()
        {
            var all = await _uow.Accounts.ListAsync(_user.CompanyId);
            var byId = all.ToDictionary(a => a.Id);
            var sb = new StringBuilder();
            sb.AppendLine("Code,Name,NameBn,ParentCode,IsGroup,Currency,IsBank,IsCash,IsControl,OpeningBalance,OpeningBalanceDate");
            foreach (var a in all.OrderBy(a => a.Code, StringComparer.Ordinal))
            {
                var parentCode = a.ParentId is int p && byId.TryGetValue(p, out var parent) ? parent.Code : "";
                sb.AppendLine(SimpleCsv.Line(a.Code, a.Name, a.NameBn, parentCode, a.IsGroup ? "1" : "0", a.CurrencyCode,
                    a.IsBankAccount ? "1" : "0", a.IsCashAccount ? "1" : "0", a.IsControlAccount ? "1" : "0",
                    a.OpeningBalance.ToString(CultureInfo.InvariantCulture), a.OpeningBalanceDate?.ToString("yyyy-MM-dd")));
            }
            return sb.ToString();
        }

        /// <summary>All-or-nothing: nothing is saved unless every row is valid. Roots are never imported.</summary>
        public async Task<ImportResultDto> ImportCsvAsync(string csv)
        {
            var result = new ImportResultDto();
            var rows = SimpleCsv.Parse(csv);
            if (rows.Count < 2) { result.Errors.Add("The file has no data rows."); return result; }

            var header = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
            int Col(string name) => header.IndexOf(name.ToLowerInvariant());
            int cCode = Col("Code"), cName = Col("Name"), cParent = Col("ParentCode");
            if (cCode < 0 || cName < 0 || cParent < 0) { result.Errors.Add("Header must include Code, Name and ParentCode."); return result; }
            int cBn = Col("NameBn"), cGroup = Col("IsGroup"), cCur = Col("Currency"), cBank = Col("IsBank"),
                cCash = Col("IsCash"), cCtl = Col("IsControl"), cOpen = Col("OpeningBalance"), cOpenDate = Col("OpeningBalanceDate");

            string Cell(List<string> r, int c) => c >= 0 && c < r.Count ? r[c].Trim() : "";
            bool Flag(List<string> r, int c) => Cell(r, c) is "1" or "true" or "TRUE" or "True" or "yes" or "Yes";

            var all = await _uow.Accounts.ListAsync(_user.CompanyId);
            var byCode = all.ToDictionary(a => a.Code, StringComparer.Ordinal);
            var created = new List<Account>();

            for (var i = 1; i < rows.Count; i++)
            {
                var r = rows[i];
                var line = i + 1;
                try
                {
                    var code = Cell(r, cCode);
                    var parentCode = Cell(r, cParent);
                    if (parentCode.Length == 0) { continue; } // root rows (exported) are skipped
                    if (byCode.ContainsKey(code)) throw new AccountingDomainException($"code '{code}' already exists");
                    if (!byCode.TryGetValue(parentCode, out var parent)) throw new AccountingDomainException($"parent '{parentCode}' not found (parents must appear before children)");

                    var account = Account.CreateChild(parent, code, Cell(r, cName), Flag(r, cGroup), Cell(r, cBn));
                    var currency = Cell(r, cCur);
                    if (currency.Length > 0) account.UpdateDetails(account.Code, account.Name, account.NameBn, currency);
                    account.SetFlags(Flag(r, cBank), Flag(r, cCash), Flag(r, cCtl), null);
                    var openText = Cell(r, cOpen);
                    if (openText.Length > 0 && decimal.TryParse(openText, NumberStyles.Number, CultureInfo.InvariantCulture, out var open) && open != 0)
                    {
                        DateTime? asOf = DateTime.TryParse(Cell(r, cOpenDate), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
                        account.SetOpeningBalance(open, asOf);
                    }
                    account.CreatedBy = _user.UserName;
                    byCode[code] = account;
                    created.Add(account);
                }
                catch (AccountingDomainException ex)
                {
                    result.Errors.Add($"Line {line}: {ex.Message}");
                }
            }

            if (result.Errors.Count > 0 || created.Count == 0)
            {
                if (created.Count == 0 && result.Errors.Count == 0) result.Errors.Add("No new accounts found in the file.");
                return result;
            }

            foreach (var account in created) await _uow.Accounts.AddAsync(account);
            await _audit.LogAsync("Import", Entity, "csv", after: new { Count = created.Count, Codes = created.Select(a => a.Code) });
            await _uow.SaveChangesAsync();
            result.Created = created.Count;
            return result;
        }

        private async Task EnsureCodeFreeAsync(string code, int? excludeId)
        {
            if (await _uow.Accounts.CodeExistsAsync(_user.CompanyId, code.Trim(), excludeId))
                throw new AccountingDomainException($"Account code '{code.Trim()}' is already in use.");
        }

        private static void ApplyOptional(Account account, AccountSaveDto dto)
        {
            account.SetFlags(dto.IsBankAccount, dto.IsCashAccount, dto.IsControlAccount, dto.TaxCodeId);
            account.SetOpeningBalance(dto.OpeningBalance, dto.OpeningBalanceDate);
            if (!string.Equals(account.CurrencyCode, dto.CurrencyCode?.Trim(), StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(dto.CurrencyCode))
                account.UpdateDetails(account.Code, account.Name, account.NameBn, dto.CurrencyCode);
        }

        private static List<Account> CollectSubtree(List<Account> all, Account root)
        {
            var result = new List<Account> { root };
            var queue = new Queue<Account>();
            queue.Enqueue(root);
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                foreach (var child in all.Where(a => a.ParentId == current.Id))
                {
                    result.Add(child);
                    queue.Enqueue(child);
                }
            }
            return result;
        }

        private static void RelevelDescendants(List<Account> all, Account node)
        {
            foreach (var child in all.Where(a => a.ParentId == node.Id))
            {
                child.SetLevel(node.Level + 1);
                RelevelDescendants(all, child);
            }
        }
    }
}
