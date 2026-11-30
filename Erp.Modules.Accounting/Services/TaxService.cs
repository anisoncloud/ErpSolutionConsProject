using System.Globalization;
using System.Text;
using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.MappingDto;
using Erp.Modules.Accounting.Repositories;
using Erp.Modules.Accounting.Security;

namespace Erp.Modules.Accounting.Services
{
    public interface ITaxService
    {
        Task<List<TaxCodeDto>> ListAsync(bool activeOnly = false);
        Task<TaxCodeDto?> GetAsync(int id);
        Task<int> SaveAsync(TaxCodeDto dto);
        Task SetActiveAsync(int id, bool active);
        /// <summary>Ledger accounts a tax of this kind may post to.</summary>
        Task<List<AccountNodeDto>> GetLedgerAccountsAsync();
        Task<VatSummaryDto> GetSummaryAsync(DateTime from, DateTime to);
        Task<TaxRegisterDto> GetRegisterAsync(DateTime from, DateTime to, TaxKind? kind);
        string RegisterToCsv(TaxRegisterDto register);
        string PolicyName { get; }
    }

    public class TaxService : ITaxService
    {
        private const string Entity = "TaxCode";
        private readonly IAccountingUnitOfWork _uow;
        private readonly IAccountingUserContext _user;
        private readonly IAuditService _audit;
        private readonly ITaxPolicy _policy;

        public TaxService(IAccountingUnitOfWork uow, IAccountingUserContext user, IAuditService audit, ITaxPolicy policy)
        {
            _uow = uow;
            _user = user;
            _audit = audit;
            _policy = policy;
        }

        public string PolicyName => _policy.Name;

        public async Task<List<TaxCodeDto>> ListAsync(bool activeOnly = false)
        {
            var accounts = (await _uow.Accounts.ListAsync(_user.CompanyId)).ToDictionary(a => a.Id);
            return (await _uow.TaxCodes.FindAsync(t => !t.IsDeleted && t.CompanyId == _user.CompanyId && (!activeOnly || t.IsActive)))
                .OrderBy(t => t.Kind).ThenBy(t => t.Code).Select(t => ToDto(t, accounts)).ToList();
        }

        public async Task<TaxCodeDto?> GetAsync(int id)
        {
            var code = await FindAsync(id);
            if (code is null) return null;
            var accounts = (await _uow.Accounts.ListAsync(_user.CompanyId)).ToDictionary(a => a.Id);
            return ToDto(code, accounts);
        }

        public async Task<int> SaveAsync(TaxCodeDto dto)
        {
            _user.Require(AccountingPermissions.TaxManage);
            Account? ledger = null;
            if (dto.LedgerAccountId is int ledgerId)
                ledger = (await _uow.Accounts.ListAsync(_user.CompanyId)).FirstOrDefault(a => a.Id == ledgerId)
                         ?? throw new AccountingDomainException("The ledger account was not found.");
            var code = (dto.Code ?? string.Empty).Trim().ToUpperInvariant();
            var clash = await _uow.TaxCodes.FindAsync(t => !t.IsDeleted && t.CompanyId == _user.CompanyId && t.Code == code && t.Id != dto.Id);
            if (clash.Any()) throw new AccountingDomainException($"The code '{code}' is already used.");

            if (dto.Id == 0)
            {
                var created = TaxCode.Create(_user.CompanyId, dto.Code!, dto.Name, dto.Kind, dto.RatePercent, dto.EffectiveFrom, dto.EffectiveTo,
                    ledger, dto.Rounding, dto.Notes, _user.UserName);
                await _uow.TaxCodes.AddAsync(created);
                await _uow.SaveChangesAsync();
                await _audit.LogAsync("Create", Entity, created.Id, after: Snapshot(created));
                await _uow.SaveChangesAsync();
                return created.Id;
            }

            var existing = await FindAsync(dto.Id) ?? throw new AccountingDomainException("The tax code was not found.");
            var before = Snapshot(existing);
            // Posted lines keep the rate they were computed with, so changing the rate only affects new documents.
            existing.Update(dto.Code!, dto.Name, dto.Kind, dto.RatePercent, dto.EffectiveFrom, dto.EffectiveTo, ledger, dto.Rounding, dto.Notes, _user.UserName);
            await _audit.LogAsync("Update", Entity, existing.Id, before, Snapshot(existing));
            await _uow.SaveChangesAsync();
            return existing.Id;
        }

        public async Task SetActiveAsync(int id, bool active)
        {
            _user.Require(AccountingPermissions.TaxManage);
            var code = await FindAsync(id) ?? throw new AccountingDomainException("The tax code was not found.");
            var before = Snapshot(code);
            code.SetActive(active, _user.UserName);
            await _audit.LogAsync(active ? "Activate" : "Deactivate", Entity, id, before, Snapshot(code));
            await _uow.SaveChangesAsync();
        }

        public async Task<List<AccountNodeDto>> GetLedgerAccountsAsync() =>
            (await _uow.Accounts.ListAsync(_user.CompanyId))
                .Where(a => a.CanReceivePostings && !a.IsControlAccount && a.AccountType is AccountType.Asset or AccountType.Liability)
                .OrderBy(a => a.Code, StringComparer.Ordinal).Select(a => a.ToNodeDto()).ToList();

        public async Task<TaxRegisterDto> GetRegisterAsync(DateTime from, DateTime to, TaxKind? kind)
        {
            _user.Require(AccountingPermissions.TaxView, AccountingPermissions.ReportView);
            var rows = await _uow.Vouchers.GetTaxLinesAsync(_user.CompanyId, from.Date, to.Date);
            var codes = (await _uow.TaxCodes.FindAsync(t => t.CompanyId == _user.CompanyId)).ToDictionary(t => t.Id);
            var partyIds = rows.Where(r => r.PartyId != null).Select(r => r.PartyId!.Value).Distinct().ToList();
            var parties = partyIds.Count == 0 ? new Dictionary<int, Party>()
                : (await _uow.Parties.ListAsync(_user.CompanyId)).Where(p => partyIds.Contains(p.Id)).ToDictionary(p => p.Id);

            var result = new TaxRegisterDto { From = from.Date, To = to.Date, Kind = kind };
            foreach (var r in rows)
            {
                if (!codes.TryGetValue(r.TaxCodeId, out var code) || (kind != null && code.Kind != kind)) continue;
                parties.TryGetValue(r.PartyId ?? 0, out var party);
                // A tax you owe is a credit; one you recover is a debit. Credit notes post the other way and so come out negative.
                var owed = code.Kind is TaxKind.OutputVat or TaxKind.Tds or TaxKind.Vds;
                var sign = (owed ? r.Credit - r.Debit : r.Debit - r.Credit) >= 0 ? 1m : -1m;
                result.Rows.Add(new TaxRegisterRowDto
                {
                    Date = r.VoucherDate, VoucherId = r.VoucherId, VoucherNo = r.VoucherNo, VoucherType = r.VoucherType, Reference = r.Reference,
                    PartyName = party?.Name, PartyTin = party?.Tin, PartyBin = party?.Bin,
                    TaxCode = code.Code, Kind = code.Kind, Rate = r.TaxRate ?? code.RatePercent,
                    Base = sign * (r.TaxBase ?? 0), Tax = owed ? r.Credit - r.Debit : r.Debit - r.Credit
                });
            }
            return result;
        }

        public async Task<VatSummaryDto> GetSummaryAsync(DateTime from, DateTime to)
        {
            var register = await GetRegisterAsync(from, to, null);
            decimal Sum(TaxKind k) => register.Rows.Where(r => r.Kind == k).Sum(r => r.Tax);
            decimal Base(TaxKind k) => register.Rows.Where(r => r.Kind == k).Sum(r => r.Base);
            var summary = new VatSummaryDto
            {
                From = from.Date, To = to.Date,
                OutputVat = Sum(TaxKind.OutputVat), OutputBase = Base(TaxKind.OutputVat),
                InputVat = Sum(TaxKind.InputVat), InputBase = Base(TaxKind.InputVat),
                Ait = Sum(TaxKind.Ait), Tds = Sum(TaxKind.Tds), Vds = Sum(TaxKind.Vds)
            };

            // what each mapped tax ledger holds right now, so payments to the authority show up
            var codes = (await _uow.TaxCodes.FindAsync(t => !t.IsDeleted && t.CompanyId == _user.CompanyId && t.LedgerAccountId != null)).ToList();
            var accounts = (await _uow.Accounts.ListAsync(_user.CompanyId)).ToDictionary(a => a.Id);
            foreach (var group in codes.GroupBy(c => c.LedgerAccountId!.Value))
            {
                var totals = (await _uow.LedgerEntries.GetTotalsAsync(_user.CompanyId, to.Date.AddDays(1), to.Date.AddDays(1), group.Key)).FirstOrDefault();
                var net = totals is null ? 0 : totals.OpenDebit - totals.OpenCredit;
                var kind = group.First().Kind;
                var owed = kind is TaxKind.OutputVat or TaxKind.Tds or TaxKind.Vds;
                summary.Ledgers.Add(new TaxLedgerBalanceDto
                {
                    AccountName = accounts.TryGetValue(group.Key, out var a) ? $"{a.Code} {a.Name}" : "?",
                    Kind = kind, Balance = owed ? -net : net
                });
            }
            return summary;
        }

        public string RegisterToCsv(TaxRegisterDto r)
        {
            var sb = new StringBuilder();
            // Data for return preparation only: layout is generic, not an official Mushak form.
            sb.AppendLine("Date,Voucher,Type,Invoice/Ref,Party,TIN,BIN,Tax code,Kind,Rate %,Taxable amount,Tax");
            foreach (var x in r.Rows)
                sb.AppendLine(string.Join(',', x.Date.ToString("yyyy-MM-dd"), Csv(x.VoucherNo), x.VoucherType, Csv(x.Reference), Csv(x.PartyName),
                    Csv(x.PartyTin), Csv(x.PartyBin), Csv(x.TaxCode), x.Kind,
                    x.Rate.ToString("0.####", CultureInfo.InvariantCulture), x.Base.ToString("0.00", CultureInfo.InvariantCulture),
                    x.Tax.ToString("0.00", CultureInfo.InvariantCulture)));
            return sb.ToString();
        }

        private static string Csv(string? v)
        {
            if (string.IsNullOrEmpty(v)) return "";
            // quote, and neutralise spreadsheet formulas
            if ("=+-@".Contains(v[0])) v = "'" + v;
            return "\"" + v.Replace("\"", "\"\"") + "\"";
        }

        private async Task<TaxCode?> FindAsync(int id) =>
            (await _uow.TaxCodes.FindAsync(t => t.Id == id && !t.IsDeleted && t.CompanyId == _user.CompanyId)).FirstOrDefault();

        private static TaxCodeDto ToDto(TaxCode t, IReadOnlyDictionary<int, Account> accounts) => new()
        {
            Id = t.Id, Code = t.Code, Name = t.Name, Kind = t.Kind, RatePercent = t.RatePercent, EffectiveFrom = t.EffectiveFrom, EffectiveTo = t.EffectiveTo,
            LedgerAccountId = t.LedgerAccountId, Rounding = t.Rounding, Notes = t.Notes, IsActive = t.IsActive,
            LedgerAccountName = t.LedgerAccountId is int id && accounts.TryGetValue(id, out var a) ? $"{a.Code} {a.Name}" : null
        };

        private static object Snapshot(TaxCode t) => new { t.Code, t.Name, t.Kind, t.RatePercent, t.EffectiveFrom, t.EffectiveTo, t.LedgerAccountId, t.Rounding, t.IsActive };
    }
}
