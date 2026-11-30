using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.MappingDto;
using Erp.Modules.Accounting.Repositories;

namespace Erp.Modules.Accounting.Services
{
    public interface IReportService
    {
        /// <summary>Current fiscal year to date (or the calendar year if none is defined).</summary>
        Task<DateRangeDto> DefaultRangeAsync();
        Task<TrialBalanceDto> TrialBalanceAsync(DateTime from, DateTime to, bool hideZero);
        Task<GeneralLedgerDto> GeneralLedgerAsync(int accountId, DateTime from, DateTime to);
        Task<IncomeStatementDto> IncomeStatementAsync(DateTime from, DateTime to);
        Task<BalanceSheetDto> BalanceSheetAsync(DateTime asOf);
        Task<DayBookDto> DayBookAsync(DateTime from, DateTime to);
        /// <summary>Accounts that can be picked in the ledger report (all postable accounts), or only cash/bank ones.</summary>
        Task<List<AccountNodeDto>> LedgerAccountsAsync(bool cashAndBankOnly);
        Task<List<CashBankBalanceDto>> CashBankBalancesAsync(DateTime asOf);
    }

    public class ReportService : IReportService
    {
        private const int RowLimit = 2000;
        private readonly IAccountingUnitOfWork _uow;
        private readonly IAccountingUserContext _user;

        public ReportService(IAccountingUnitOfWork uow, IAccountingUserContext user)
        {
            _uow = uow;
            _user = user;
        }

        public async Task<DateRangeDto> DefaultRangeAsync()
        {
            var today = DateTime.Today;
            var year = (await _uow.FiscalYears.ListAsync(_user.CompanyId)).FirstOrDefault(y => y.StartDate <= today && today <= y.EndDate);
            return year is null
                ? new DateRangeDto { From = new DateTime(today.Year, 1, 1), To = today }
                : new DateRangeDto { From = year.StartDate, To = today };
        }

        public async Task<TrialBalanceDto> TrialBalanceAsync(DateTime from, DateTime to, bool hideZero)
        {
            Check(from, to);
            var accounts = await _uow.Accounts.ListAsync(_user.CompanyId);
            var totals = ReportBuilder.ApplyOpeningBalances(accounts,
                await _uow.LedgerEntries.GetTotalsAsync(_user.CompanyId, from, to), from.Date, to.Date);
            return ReportBuilder.TrialBalance(accounts, totals, from.Date, to.Date, hideZero);
        }

        public async Task<GeneralLedgerDto> GeneralLedgerAsync(int accountId, DateTime from, DateTime to)
        {
            Check(from, to);
            var accounts = await _uow.Accounts.ListAsync(_user.CompanyId);
            var account = accounts.FirstOrDefault(a => a.Id == accountId) ?? throw new AccountingDomainException("Account not found.");
            if (account.IsGroup) throw new AccountingDomainException("Choose a postable account; group accounts hold no entries.");

            var totals = ReportBuilder.ApplyOpeningBalances(new[] { account },
                await _uow.LedgerEntries.GetTotalsAsync(_user.CompanyId, from, to, accountId), from.Date, to.Date);
            var t = totals.FirstOrDefault(x => x.AccountId == accountId);
            var opening = t is null ? 0m : t.OpenDebit - t.OpenCredit;

            var entries = await _uow.LedgerEntries.GetEntriesAsync(_user.CompanyId, from, to, accountId, RowLimit);
            var truncated = entries.Count > RowLimit;
            return ReportBuilder.GeneralLedger(account, opening, entries.Take(RowLimit), from.Date, to.Date, truncated);
        }

        public async Task<IncomeStatementDto> IncomeStatementAsync(DateTime from, DateTime to)
        {
            Check(from, to);
            var accounts = await _uow.Accounts.ListAsync(_user.CompanyId);
            // closing entries are left out, otherwise a closed year would report no profit
            var totals = ReportBuilder.ApplyOpeningBalances(accounts,
                await _uow.LedgerEntries.GetTotalsAsync(_user.CompanyId, from, to, excludeClosing: true), from.Date, to.Date);
            return ReportBuilder.IncomeStatement(accounts, totals, from.Date, to.Date);
        }

        public async Task<BalanceSheetDto> BalanceSheetAsync(DateTime asOf)
        {
            var accounts = await _uow.Accounts.ListAsync(_user.CompanyId);
            var totals = ReportBuilder.ApplyOpeningBalances(accounts,
                await _uow.LedgerEntries.GetTotalsAsync(_user.CompanyId, DateTime.MinValue, asOf), DateTime.MinValue, asOf.Date);
            return ReportBuilder.BalanceSheet(accounts, totals, asOf.Date);
        }

        public async Task<DayBookDto> DayBookAsync(DateTime from, DateTime to)
        {
            Check(from, to);
            var entries = await _uow.LedgerEntries.GetEntriesAsync(_user.CompanyId, from, to, null, RowLimit);
            return new DayBookDto { From = from.Date, To = to.Date, Entries = entries.Take(RowLimit).ToList(), Truncated = entries.Count > RowLimit };
        }

        public async Task<List<AccountNodeDto>> LedgerAccountsAsync(bool cashAndBankOnly) =>
            (await _uow.Accounts.ListAsync(_user.CompanyId))
                .Where(a => !a.IsGroup && (!cashAndBankOnly || a.IsCashAccount || a.IsBankAccount))
                .OrderBy(a => a.Code, StringComparer.Ordinal).Select(a => a.ToNodeDto()).ToList();

        public async Task<List<CashBankBalanceDto>> CashBankBalancesAsync(DateTime asOf)
        {
            var accounts = (await _uow.Accounts.ListAsync(_user.CompanyId)).ToList();
            var totals = ReportBuilder.ApplyOpeningBalances(accounts,
                await _uow.LedgerEntries.GetTotalsAsync(_user.CompanyId, DateTime.MinValue, asOf), DateTime.MinValue, asOf.Date)
                .ToDictionary(t => t.AccountId);
            return accounts.Where(a => !a.IsGroup && (a.IsCashAccount || a.IsBankAccount)).OrderBy(a => a.Code, StringComparer.Ordinal)
                .Select(a =>
                {
                    totals.TryGetValue(a.Id, out var t);
                    return new CashBankBalanceDto
                    {
                        AccountId = a.Id, Code = a.Code, Name = a.Name, IsBank = a.IsBankAccount,
                        Balance = t is null ? 0 : t.OpenDebit + t.PeriodDebit - t.OpenCredit - t.PeriodCredit
                    };
                }).ToList();
        }

        private static void Check(DateTime from, DateTime to)
        {
            if (to.Date < from.Date) throw new AccountingDomainException("The end date cannot be before the start date.");
        }
    }
}
