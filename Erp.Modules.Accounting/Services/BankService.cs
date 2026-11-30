using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.MappingDto;
using Erp.Modules.Accounting.Repositories;
using Erp.Modules.Accounting.Security;

namespace Erp.Modules.Accounting.Services
{
    public interface IBankService
    {
        Task<List<BankAccountDto>> ListAccountsAsync();
        Task<BankAccountDto?> GetAccountAsync(int id);
        /// <summary>Bank ledgers from the chart of accounts that are not registered yet (plus the one being edited).</summary>
        Task<List<AccountNodeDto>> GetBankLedgersAsync(int? includingAccountId = null);
        Task<int> SaveAccountAsync(BankAccountDto dto);

        Task<List<BankStatementDto>> ListStatementsAsync(int bankAccountId);
        Task<int> ImportStatementAsync(ImportStatementDto dto);
        Task<WorkbenchDto?> GetWorkbenchAsync(int statementId);

        Task<int> AutoMatchAsync(int bankAccountId, int windowDays = 5);
        Task MatchAsync(int bankAccountId, IReadOnlyCollection<int> lineIds, IReadOnlyCollection<int> entryIds);
        Task UnmatchAsync(Guid groupId);
        /// <summary>Drafts a receipt/payment from a statement line the books are missing (bank charge, interest, excise duty).</summary>
        Task<int> CreateAdjustmentAsync(int lineId, int counterAccountId, string? narration);
        Task<List<AccountNodeDto>> GetAdjustmentAccountsAsync();

        Task<List<ChequeDto>> ListChequesAsync(int? bankAccountId, ChequeStatus? status);
        Task<int> SaveChequeAsync(ChequeDto dto);
        Task SetChequeStatusAsync(int id, ChequeStatus status, DateTime date, string? note);

        Task<ReconciliationDto?> GetReconciliationAsync(int statementId);
        Task CompleteReconciliationAsync(int statementId);
    }

    public class BankService : IBankService
    {
        private readonly IAccountingUnitOfWork _uow;
        private readonly IAccountingUserContext _user;
        private readonly IAuditService _audit;
        private readonly IVoucherService _vouchers;
        private readonly IEnumerable<IBankStatementParser> _parsers;

        public BankService(IAccountingUnitOfWork uow, IAccountingUserContext user, IAuditService audit, IVoucherService vouchers,
            IEnumerable<IBankStatementParser> parsers)
        {
            _uow = uow;
            _user = user;
            _audit = audit;
            _vouchers = vouchers;
            _parsers = parsers;
        }

        // ================= bank accounts =================

        public async Task<List<BankAccountDto>> ListAccountsAsync()
        {
            _user.Require(AccountingPermissions.BankView);
            var banks = await LiveBanksAsync();
            var accounts = (await _uow.Accounts.ListAsync(_user.CompanyId)).ToDictionary(a => a.Id);
            var result = new List<BankAccountDto>();
            foreach (var b in banks.OrderBy(b => b.BankName))
            {
                var dto = ToDto(b, accounts);
                var state = await LoadAsync(b.Id);
                dto.UnmatchedLines = state.Lines.Count(l => !state.LineGroup.ContainsKey(l.Id));
                dto.LastReconciledTo = state.Reconciliations.Count == 0 ? null : state.Reconciliations.Max(r => r.AsOfDate);
                result.Add(dto);
            }
            return result;
        }

        public async Task<BankAccountDto?> GetAccountAsync(int id)
        {
            _user.Require(AccountingPermissions.BankView);
            var bank = (await LiveBanksAsync()).FirstOrDefault(b => b.Id == id);
            if (bank is null) return null;
            return ToDto(bank, (await _uow.Accounts.ListAsync(_user.CompanyId)).ToDictionary(a => a.Id));
        }

        public async Task<List<AccountNodeDto>> GetBankLedgersAsync(int? includingAccountId = null)
        {
            var used = (await LiveBanksAsync()).Select(b => b.AccountId).ToHashSet();
            return (await _uow.Accounts.ListAsync(_user.CompanyId))
                .Where(a => a.IsBankAccount && a.CanReceivePostings && (!used.Contains(a.Id) || a.Id == includingAccountId))
                .OrderBy(a => a.Code, StringComparer.Ordinal).Select(a => a.ToNodeDto()).ToList();
        }

        public async Task<int> SaveAccountAsync(BankAccountDto dto)
        {
            _user.Require(AccountingPermissions.BankManage);
            if (dto.Id == 0)
            {
                var ledger = (await _uow.Accounts.ListAsync(_user.CompanyId)).FirstOrDefault(a => a.Id == dto.AccountId)
                             ?? throw new AccountingDomainException("Choose the bank ledger account.");
                if ((await LiveBanksAsync()).Any(b => b.AccountId == ledger.Id))
                    throw new AccountingDomainException("That ledger account already has a bank account.");
                var bank = BankAccount.Create(_user.CompanyId, ledger, dto.BankName, dto.Branch, dto.AccountNumber, dto.CurrencyCode, _user.UserName);
                await _uow.BankAccounts.AddAsync(bank);
                await _uow.SaveChangesAsync();
                await _audit.LogAsync("Create", "BankAccount", bank.Id, after: new { bank.BankName, bank.AccountNumber, bank.AccountId });
                await _uow.SaveChangesAsync();
                return bank.Id;
            }
            var existing = await RequireBankAsync(dto.Id);
            existing.Update(dto.BankName, dto.Branch, dto.AccountNumber, dto.CurrencyCode, _user.UserName);
            if (existing.IsActive != dto.IsActive) existing.SetActive(dto.IsActive, _user.UserName);
            await _audit.LogAsync("Update", "BankAccount", existing.Id, after: new { existing.BankName, existing.AccountNumber, existing.IsActive });
            await _uow.SaveChangesAsync();
            return existing.Id;
        }

        // ================= statements =================

        public async Task<List<BankStatementDto>> ListStatementsAsync(int bankAccountId)
        {
            _user.Require(AccountingPermissions.BankView);
            await RequireBankAsync(bankAccountId);
            var state = await LoadAsync(bankAccountId);
            return state.Statements.OrderByDescending(s => s.ToDate).Select(s => ToDto(s, state)).ToList();
        }

        public async Task<int> ImportStatementAsync(ImportStatementDto dto)
        {
            _user.Require(AccountingPermissions.BankManage);
            await RequireBankAsync(dto.BankAccountId);
            var fileName = dto.FileName ?? "statement.csv";
            var parser = _parsers.FirstOrDefault(p => p.CanParse(fileName))
                         ?? throw new AccountingDomainException($"No parser handles '{fileName}'. Supported: {string.Join(", ", _parsers.Select(p => p.Name))}.");
            var parsed = parser.Parse(dto.Content ?? string.Empty);

            var opening = dto.OpeningBalance ?? parsed.OpeningBalance
                          ?? throw new AccountingDomainException("The file has no usable balance column. Enter the opening balance.");
            var closing = dto.ClosingBalance ?? parsed.ClosingBalance
                          ?? opening + parsed.Lines.Sum(l => l.Amount);
            var statement = BankStatement.Create(_user.CompanyId, dto.BankAccountId, fileName, opening, closing,
                parsed.Lines.Select(l => (l.Date, l.Description, l.Reference, l.Amount)), _user.UserName);

            var overlap = (await _uow.BankStatements.FindAsync(s => !s.IsDeleted && s.BankAccountId == dto.BankAccountId
                                                                    && s.FromDate <= statement.ToDate && s.ToDate >= statement.FromDate)).FirstOrDefault();
            if (overlap != null)
                throw new AccountingDomainException(
                    $"This statement ({statement.FromDate:dd-MMM-yyyy} to {statement.ToDate:dd-MMM-yyyy}) overlaps one already imported ({overlap.FromDate:dd-MMM-yyyy} to {overlap.ToDate:dd-MMM-yyyy}).");

            // continuity: an earlier statement must close where this one opens
            var previous = (await _uow.BankStatements.FindAsync(s => !s.IsDeleted && s.BankAccountId == dto.BankAccountId && s.ToDate < statement.FromDate))
                .OrderByDescending(s => s.ToDate).FirstOrDefault();
            if (previous != null && previous.ClosingBalance != statement.OpeningBalance)
                throw new AccountingDomainException(
                    $"The opening balance {statement.OpeningBalance:N2} does not continue from the previous statement, which closed at {previous.ClosingBalance:N2}.");

            await _uow.BankStatements.AddAsync(statement);
            await _uow.SaveChangesAsync();
            await _audit.LogAsync("Import", "BankStatement", statement.Id,
                after: new { statement.BankAccountId, statement.FromDate, statement.ToDate, statement.OpeningBalance, statement.ClosingBalance, Lines = statement.Lines.Count });
            await _uow.SaveChangesAsync();
            return statement.Id;
        }

        public async Task<WorkbenchDto?> GetWorkbenchAsync(int statementId)
        {
            _user.Require(AccountingPermissions.BankView);
            var statement = (await _uow.BankStatements.FindAsync(s => s.Id == statementId && !s.IsDeleted && s.CompanyId == _user.CompanyId)).FirstOrDefault();
            if (statement is null) return null;
            var bank = await RequireBankAsync(statement.BankAccountId);
            var state = await LoadAsync(bank.Id);
            var accounts = (await _uow.Accounts.ListAsync(_user.CompanyId)).ToDictionary(a => a.Id);

            var dto = new WorkbenchDto { Bank = ToDto(bank, accounts), Statement = ToDto(statement, state) };
            dto.UnmatchedLines = state.Lines.Where(l => !state.LineGroup.ContainsKey(l.Id)).OrderBy(l => l.Date).ThenBy(l => l.LineNo).Select(ToDto).ToList();
            dto.UnmatchedEntries = state.Items.Where(i => !state.EntryGroup.ContainsKey(i.Id) && !state.IsHistory(i)).ToList();
            dto.Matches = state.Groups.Values.Where(g => g.Lines.Any(l => l.StatementId == statementId))
                .OrderBy(g => g.Lines.Min(l => l.Date))
                .Select(g => new MatchGroupDto
                {
                    GroupId = g.Id, IsAuto = g.IsAuto, IsLocked = g.IsLocked,
                    Lines = g.Lines.Select(l => ToDto(l, g.Id)).ToList(),
                    Entries = g.Entries.Select(e => With(e, g.Id)).ToList()
                }).ToList();
            return dto;
        }

        // ================= matching =================

        public async Task<int> AutoMatchAsync(int bankAccountId, int windowDays = 5)
        {
            _user.Require(AccountingPermissions.BankManage);
            if (windowDays is < 0 or > 30) throw new AccountingDomainException("The date window must be between 0 and 30 days.");
            await RequireBankAsync(bankAccountId);
            var state = await LoadAsync(bankAccountId);

            var lines = state.Lines.Where(l => !state.LineGroup.ContainsKey(l.Id)).Select(l => new MatchLine(l.Id, l.Date, l.Reference, l.Amount));
            var entries = state.Items.Where(i => !state.EntryGroup.ContainsKey(i.Id) && !state.IsHistory(i)).Select(i => new MatchEntry(i.Id, i.Date, i.Reference, i.Net));
            var pairs = BankMatcher.AutoMatch(lines, entries, windowDays);

            var lineById = state.Lines.ToDictionary(l => l.Id);
            foreach (var p in pairs)
            {
                var group = Guid.NewGuid();
                await _uow.BankMatches.AddAsync(BankMatch.ForLine(_user.CompanyId, bankAccountId, group, p.LineId, true, _user.UserName));
                await _uow.BankMatches.AddAsync(BankMatch.ForEntry(_user.CompanyId, bankAccountId, group, p.EntryId, true, _user.UserName));
                await ClearChequesAsync(bankAccountId, lineById[p.LineId]);
            }
            if (pairs.Count > 0)
            {
                await _audit.LogAsync("AutoMatch", "BankAccount", bankAccountId, after: new { Matched = pairs.Count, windowDays });
                await _uow.SaveChangesAsync();
            }
            return pairs.Count;
        }

        public async Task MatchAsync(int bankAccountId, IReadOnlyCollection<int> lineIds, IReadOnlyCollection<int> entryIds)
        {
            _user.Require(AccountingPermissions.BankManage);
            await RequireBankAsync(bankAccountId);
            var state = await LoadAsync(bankAccountId);

            var lines = state.Lines.Where(l => lineIds.Contains(l.Id)).ToList();
            var entries = state.Items.Where(i => entryIds.Contains(i.Id)).ToList();
            if (lines.Count != lineIds.Distinct().Count() || entries.Count != entryIds.Distinct().Count())
                throw new AccountingDomainException("A selected item does not belong to this bank account.");
            if (lines.Any(l => state.LineGroup.ContainsKey(l.Id)) || entries.Any(e => state.EntryGroup.ContainsKey(e.Id)))
                throw new AccountingDomainException("A selected item is already matched. Undo that match first.");
            BankMatcher.EnsureBalanced(lines.Select(l => new MatchLine(l.Id, l.Date, l.Reference, l.Amount)).ToList(),
                entries.Select(e => new MatchEntry(e.Id, e.Date, e.Reference, e.Net)).ToList());

            var group = Guid.NewGuid();
            foreach (var l in lines)
            {
                await _uow.BankMatches.AddAsync(BankMatch.ForLine(_user.CompanyId, bankAccountId, group, l.Id, false, _user.UserName));
                await ClearChequesAsync(bankAccountId, l);
            }
            foreach (var e in entries) await _uow.BankMatches.AddAsync(BankMatch.ForEntry(_user.CompanyId, bankAccountId, group, e.Id, false, _user.UserName));
            await _audit.LogAsync("Match", "BankMatch", group.ToString(), after: new { Lines = lines.Select(l => l.Id), Entries = entries.Select(e => e.Id) });
            await _uow.SaveChangesAsync();
        }

        public async Task UnmatchAsync(Guid groupId)
        {
            _user.Require(AccountingPermissions.BankManage);
            var rows = (await _uow.BankMatches.FindAsync(m => m.GroupId == groupId && !m.IsDeleted && m.CompanyId == _user.CompanyId)).ToList();
            if (rows.Count == 0) throw new AccountingDomainException("The match was not found.");
            if (rows.Any(r => r.ReconciliationId != null))
                throw new AccountingDomainException("This match belongs to a completed reconciliation and cannot be undone.");
            foreach (var r in rows) { r.IsDeleted = true; r.UpdatedBy = _user.UserName; r.UpdatedAt = DateTime.UtcNow; }
            await _audit.LogAsync("Unmatch", "BankMatch", groupId.ToString());
            await _uow.SaveChangesAsync();
        }

        public async Task<int> CreateAdjustmentAsync(int lineId, int counterAccountId, string? narration)
        {
            _user.Require(AccountingPermissions.BankManage, AccountingPermissions.VoucherCreate);
            var line = (await _uow.BankLines.FindAsync(l => l.Id == lineId && !l.IsDeleted)).FirstOrDefault()
                       ?? throw new AccountingDomainException("The statement line was not found.");
            var bank = await RequireBankAsync(line.BankAccountId);
            var state = await LoadAsync(bank.Id);
            if (state.LineGroup.ContainsKey(line.Id)) throw new AccountingDomainException("This line is already matched.");
            if (line.AdjustmentVoucherId != null) throw new AccountingDomainException("An adjustment voucher already exists for this line.");

            var voucherId = await _vouchers.SaveDraftAsync(new VoucherSaveDto
            {
                VoucherType = line.Amount > 0 ? VoucherType.Receipt : VoucherType.Payment,
                VoucherDate = line.Date, Reference = line.Reference,
                Narration = string.IsNullOrWhiteSpace(narration) ? line.Description : narration,
                CashAccountId = bank.AccountId,
                Lines = new() { new VoucherLineDto { AccountId = counterAccountId, Amount = Math.Abs(line.Amount), Narration = line.Description } }
            });
            line.LinkAdjustment(voucherId);
            await _audit.LogAsync("Adjustment", "BankStatementLine", lineId, after: new { voucherId });
            await _uow.SaveChangesAsync();
            return voucherId;
        }

        public async Task<List<AccountNodeDto>> GetAdjustmentAccountsAsync() =>
            (await _uow.Accounts.ListAsync(_user.CompanyId))
                .Where(a => a.CanReceivePostings && !a.IsControlAccount && !a.IsBankAccount && !a.IsCashAccount)
                .OrderBy(a => a.Code, StringComparer.Ordinal).Select(a => a.ToNodeDto()).ToList();

        // ================= cheques =================

        public async Task<List<ChequeDto>> ListChequesAsync(int? bankAccountId, ChequeStatus? status)
        {
            _user.Require(AccountingPermissions.BankView);
            var banks = (await LiveBanksAsync()).ToDictionary(b => b.Id);
            var today = DateTime.Today;
            return (await _uow.Cheques.FindAsync(c => !c.IsDeleted && c.CompanyId == _user.CompanyId
                                                      && (bankAccountId == null || c.BankAccountId == bankAccountId) && (status == null || c.Status == status)))
                .OrderBy(c => c.Status).ThenBy(c => c.ChequeDate).ThenBy(c => c.ChequeNo)
                .Select(c => ToDto(c, banks, today)).ToList();
        }

        public async Task<int> SaveChequeAsync(ChequeDto dto)
        {
            _user.Require(AccountingPermissions.BankManage);
            await RequireBankAsync(dto.BankAccountId);
            var no = (dto.ChequeNo ?? string.Empty).Trim();
            if ((await _uow.Cheques.FindAsync(c => !c.IsDeleted && c.BankAccountId == dto.BankAccountId && c.Direction == dto.Direction && c.ChequeNo == no)).Any())
                throw new AccountingDomainException($"Cheque {no} is already registered for this bank account.");
            var cheque = Cheque.Create(_user.CompanyId, dto.BankAccountId, dto.Direction, dto.ChequeNo!, dto.ChequeDate, dto.Amount, dto.Party, dto.VoucherId, dto.Notes, _user.UserName);
            await _uow.Cheques.AddAsync(cheque);
            await _uow.SaveChangesAsync();
            await _audit.LogAsync("Create", "Cheque", cheque.Id, after: new { cheque.ChequeNo, cheque.Amount, cheque.Direction, cheque.ChequeDate });
            await _uow.SaveChangesAsync();
            return cheque.Id;
        }

        public async Task SetChequeStatusAsync(int id, ChequeStatus status, DateTime date, string? note)
        {
            _user.Require(AccountingPermissions.BankManage);
            var cheque = (await _uow.Cheques.FindAsync(c => c.Id == id && !c.IsDeleted && c.CompanyId == _user.CompanyId)).FirstOrDefault()
                         ?? throw new AccountingDomainException("The cheque was not found.");
            var before = cheque.Status;
            switch (status)
            {
                case ChequeStatus.Cleared: cheque.Clear(date, _user.UserName); break;
                case ChequeStatus.Bounced: cheque.Bounce(date, note, _user.UserName); break;
                case ChequeStatus.Cancelled: cheque.Cancel(date, _user.UserName); break;
                default: throw new AccountingDomainException("Choose cleared, bounced or cancelled.");
            }
            await _audit.LogAsync("Status", "Cheque", id, new { Status = before }, new { cheque.Status, date });
            await _uow.SaveChangesAsync();
        }

        // ================= reconciliation =================

        public async Task<ReconciliationDto?> GetReconciliationAsync(int statementId)
        {
            _user.Require(AccountingPermissions.BankView);
            var statement = (await _uow.BankStatements.FindAsync(s => s.Id == statementId && !s.IsDeleted && s.CompanyId == _user.CompanyId)).FirstOrDefault();
            if (statement is null) return null;
            var bank = await RequireBankAsync(statement.BankAccountId);
            var state = await LoadAsync(bank.Id);
            var accounts = (await _uow.Accounts.ListAsync(_user.CompanyId)).ToDictionary(a => a.Id);
            var asOf = statement.ToDate;

            var uncleared = state.UnclearedAt(asOf);
            var unrecorded = state.UnrecordedAt(asOf);
            var gl = await GlBalanceAsync(accounts[bank.AccountId], asOf);
            var figures = BankReconciler.Compute(statement.ClosingBalance, gl,
                uncleared.Select(e => new MatchEntry(e.Id, e.Date, e.Reference, e.Net)),
                unrecorded.Select(l => new MatchLine(l.Id, l.Date, l.Reference, l.Amount)));

            var done = state.Reconciliations.FirstOrDefault(r => r.StatementId == statementId);
            return new ReconciliationDto
            {
                Bank = ToDto(bank, accounts), Statement = ToDto(statement, state), Figures = figures,
                DepositsInTransit = uncleared.Where(e => e.Net > 0).ToList(),
                OutstandingPayments = uncleared.Where(e => e.Net < 0).ToList(),
                UnrecordedLines = unrecorded.Select(ToDto).ToList(),
                IsComplete = done != null, CompletedBy = done?.CompletedBy, CompletedAt = done?.CompletedAt
            };
        }

        public async Task CompleteReconciliationAsync(int statementId)
        {
            _user.Require(AccountingPermissions.BankReconcile);
            var view = await GetReconciliationAsync(statementId) ?? throw new AccountingDomainException("The statement was not found.");
            if (view.IsComplete) throw new AccountingDomainException("This statement is already reconciled.");
            var asOf = view.Statement.ToDate;

            await _uow.ExecuteInTransactionAsync(async () =>
            {
                var recon = BankReconciliation.Complete(_user.CompanyId, view.Bank.Id, statementId, asOf, view.Figures, _user.UserName);
                await _uow.BankReconciliations.AddAsync(recon);
                await _uow.SaveChangesAsync();

                // lock every match that is entirely inside the reconciled period
                var state = await LoadAsync(view.Bank.Id);
                var lockedGroups = state.Groups.Values.Where(g => g.Lines.All(l => l.Date <= asOf) && g.Entries.All(e => e.Date <= asOf)).Select(g => g.Id).ToHashSet();
                foreach (var m in await _uow.BankMatches.FindAsync(m => m.BankAccountId == view.Bank.Id && !m.IsDeleted))
                    if (lockedGroups.Contains(m.GroupId)) m.Lock(recon.Id);
                await _audit.LogAsync("Reconcile", "BankReconciliation", recon.Id, after: new { statementId, asOf, view.Figures.StatementBalance, view.Figures.GlBalance });
                await _uow.SaveChangesAsync();
                return 0;
            });
        }

        // ================= state =================

        private sealed class MatchGroup
        {
            public Guid Id { get; init; }
            public bool IsAuto { get; init; }
            public bool IsLocked { get; init; }
            public List<BankStatementLine> Lines { get; } = new();
            public List<BankLedgerItemDto> Entries { get; } = new();
        }

        private sealed class BankState
        {
            public List<BankStatement> Statements { get; init; } = new();
            public List<BankStatementLine> Lines { get; init; } = new();
            public List<BankLedgerItemDto> Items { get; init; } = new();
            public List<BankReconciliation> Reconciliations { get; init; } = new();
            public Dictionary<Guid, MatchGroup> Groups { get; init; } = new();
            public Dictionary<int, Guid> LineGroup { get; init; } = new();
            public Dictionary<int, Guid> EntryGroup { get; init; } = new();
            public DateTime? Cutoff { get; init; }

            /// <summary>Entries before the first imported statement are assumed to be in its opening balance already.</summary>
            public bool IsHistory(BankLedgerItemDto item) => Cutoff is { } c && item.Date < c;

            /// <summary>Entries up to a date that the bank had not yet processed by then.</summary>
            public List<BankLedgerItemDto> UnclearedAt(DateTime asOf) =>
                Items.Where(i => i.Date <= asOf && !IsHistory(i) &&
                                 (!EntryGroup.TryGetValue(i.Id, out var g) || Groups[g].Lines.Any(l => l.Date > asOf))).ToList();

            /// <summary>Statement lines up to a date that the books did not yet have.</summary>
            public List<BankStatementLine> UnrecordedAt(DateTime asOf) =>
                Lines.Where(l => l.Date <= asOf &&
                                 (!LineGroup.TryGetValue(l.Id, out var g) || Groups[g].Entries.Any(e => e.Date > asOf))).ToList();
        }

        private async Task<BankState> LoadAsync(int bankAccountId)
        {
            var bank = (await LiveBanksAsync()).First(b => b.Id == bankAccountId);
            var statements = (await _uow.BankStatements.FindAsync(s => !s.IsDeleted && s.BankAccountId == bankAccountId)).ToList();
            var lines = (await _uow.BankLines.FindAsync(l => !l.IsDeleted && l.BankAccountId == bankAccountId)).ToList();
            var items = await _uow.LedgerEntries.GetBankItemsAsync(_user.CompanyId, bank.AccountId);
            var matches = (await _uow.BankMatches.FindAsync(m => !m.IsDeleted && m.BankAccountId == bankAccountId)).ToList();
            var recons = (await _uow.BankReconciliations.FindAsync(r => !r.IsDeleted && r.BankAccountId == bankAccountId)).ToList();

            var lineById = lines.ToDictionary(l => l.Id);
            var itemById = items.ToDictionary(i => i.Id);
            var state = new BankState
            {
                Statements = statements, Lines = lines, Items = items, Reconciliations = recons,
                Cutoff = statements.Count == 0 ? null : statements.Min(s => s.FromDate)
            };
            foreach (var g in matches.GroupBy(m => m.GroupId))
            {
                var group = new MatchGroup { Id = g.Key, IsAuto = g.All(m => m.IsAuto), IsLocked = g.Any(m => m.ReconciliationId != null) };
                foreach (var m in g)
                {
                    if (m.StatementLineId is int lid && lineById.TryGetValue(lid, out var line)) { group.Lines.Add(line); state.LineGroup[lid] = g.Key; }
                    if (m.LedgerEntryId is int eid && itemById.TryGetValue(eid, out var item)) { group.Entries.Add(item); state.EntryGroup[eid] = g.Key; }
                }
                state.Groups[g.Key] = group;
            }
            return state;
        }

        private async Task<decimal> GlBalanceAsync(Account ledger, DateTime asOf)
        {
            var next = asOf.Date.AddDays(1);
            var totals = ReportBuilder.ApplyOpeningBalances(new[] { ledger },
                await _uow.LedgerEntries.GetTotalsAsync(_user.CompanyId, next, next, ledger.Id), next, next);
            var t = totals.FirstOrDefault(x => x.AccountId == ledger.Id);
            return t is null ? 0m : t.OpenDebit - t.OpenCredit;
        }

        /// <summary>A cheque whose number appears on a matched statement line has cleared.</summary>
        private async Task ClearChequesAsync(int bankAccountId, BankStatementLine line)
        {
            if (string.IsNullOrWhiteSpace(line.Reference)) return;
            var direction = line.Amount < 0 ? ChequeDirection.Issued : ChequeDirection.Received;
            var no = line.Reference.Trim().TrimStart('0');
            var open = await _uow.Cheques.FindAsync(c => !c.IsDeleted && c.BankAccountId == bankAccountId && c.Direction == direction
                                                         && c.Status == ChequeStatus.Issued && c.Amount == Math.Abs(line.Amount));
            foreach (var c in open.Where(c => c.ChequeNo.TrimStart('0').Equals(no, StringComparison.OrdinalIgnoreCase)))
                c.Clear(line.Date, _user.UserName);
        }

        private async Task<List<BankAccount>> LiveBanksAsync() =>
            (await _uow.BankAccounts.FindAsync(b => !b.IsDeleted && b.CompanyId == _user.CompanyId)).ToList();

        private async Task<BankAccount> RequireBankAsync(int id) =>
            (await LiveBanksAsync()).FirstOrDefault(b => b.Id == id) ?? throw new AccountingDomainException("The bank account was not found.");

        // ================= mapping =================

        private static BankAccountDto ToDto(BankAccount b, IReadOnlyDictionary<int, Account> accounts) => new()
        {
            Id = b.Id, AccountId = b.AccountId, BankName = b.BankName, Branch = b.Branch, AccountNumber = b.AccountNumber,
            CurrencyCode = b.CurrencyCode, IsActive = b.IsActive,
            LedgerName = accounts.TryGetValue(b.AccountId, out var a) ? $"{a.Code} {a.Name}" : null
        };

        private static BankStatementDto ToDto(BankStatement s, BankState state) => new()
        {
            Id = s.Id, BankAccountId = s.BankAccountId, FileName = s.FileName, FromDate = s.FromDate, ToDate = s.ToDate,
            OpeningBalance = s.OpeningBalance, ClosingBalance = s.ClosingBalance,
            LineCount = state.Lines.Count(l => l.StatementId == s.Id),
            UnmatchedCount = state.Lines.Count(l => l.StatementId == s.Id && !state.LineGroup.ContainsKey(l.Id)),
            IsReconciled = state.Reconciliations.Any(r => r.StatementId == s.Id)
        };

        private static BankLineDto ToDto(BankStatementLine l) => ToDto(l, null);

        private static BankLineDto ToDto(BankStatementLine l, Guid? group) => new()
        {
            Id = l.Id, StatementId = l.StatementId, Date = l.Date, Description = l.Description, Reference = l.Reference,
            Amount = l.Amount, AdjustmentVoucherId = l.AdjustmentVoucherId, GroupId = group
        };

        private static BankLedgerItemDto With(BankLedgerItemDto e, Guid group) => new()
        {
            Id = e.Id, Date = e.Date, VoucherId = e.VoucherId, VoucherNo = e.VoucherNo, Reference = e.Reference, Narration = e.Narration, Net = e.Net, GroupId = group
        };

        private static ChequeDto ToDto(Cheque c, IReadOnlyDictionary<int, BankAccount> banks, DateTime today) => new()
        {
            Id = c.Id, BankAccountId = c.BankAccountId, BankName = banks.TryGetValue(c.BankAccountId, out var b) ? b.BankName : null,
            Direction = c.Direction, ChequeNo = c.ChequeNo, ChequeDate = c.ChequeDate, Amount = c.Amount, Party = c.Party,
            VoucherId = c.VoucherId, Status = c.Status, StatusDate = c.StatusDate, Notes = c.Notes, IsPostDated = c.IsPostDated(today)
        };
    }
}
