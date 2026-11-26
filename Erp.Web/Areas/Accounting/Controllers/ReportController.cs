using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Security;
using Erp.Modules.Accounting.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Accounting.Controllers
{
    [Area("Accounting")]
    [Authorize(Policy = AccountingPermissions.ReportView)]
    public class ReportController : Controller
    {
        private readonly IReportService _reports;

        public ReportController(IReportService reports) => _reports = reports;

        [HttpGet]
        public IActionResult Index() => View();

        [HttpGet]
        public async Task<IActionResult> TrialBalance(DateTime? from, DateTime? to, bool hideZero = true)
        {
            var range = await RangeAsync(from, to);
            return await Run(() => _reports.TrialBalanceAsync(range.From, range.To, hideZero),
                new TrialBalanceDto { From = range.From, To = range.To, HideZero = hideZero });
        }

        [HttpGet]
        public Task<IActionResult> GeneralLedger(int? accountId, DateTime? from, DateTime? to) => Ledger(accountId, from, to, cashBook: false);

        [HttpGet]
        public Task<IActionResult> CashBook(int? accountId, DateTime? from, DateTime? to) => Ledger(accountId, from, to, cashBook: true);

        [HttpGet]
        public async Task<IActionResult> IncomeStatement(DateTime? from, DateTime? to)
        {
            var range = await RangeAsync(from, to);
            return await Run(() => _reports.IncomeStatementAsync(range.From, range.To),
                new IncomeStatementDto { From = range.From, To = range.To });
        }

        [HttpGet]
        public async Task<IActionResult> BalanceSheet(DateTime? asOf)
        {
            var date = (asOf ?? DateTime.Today).Date;
            return await Run(() => _reports.BalanceSheetAsync(date), new BalanceSheetDto { AsOf = date });
        }

        [HttpGet]
        public async Task<IActionResult> DayBook(DateTime? from, DateTime? to)
        {
            var range = await RangeAsync(from, to);
            return await Run(() => _reports.DayBookAsync(range.From, range.To), new DayBookDto { From = range.From, To = range.To });
        }

        private async Task<IActionResult> Ledger(int? accountId, DateTime? from, DateTime? to, bool cashBook)
        {
            var range = await RangeAsync(from, to);
            ViewBag.CashBook = cashBook;
            ViewBag.Accounts = await _reports.LedgerAccountsAsync(cashBook);
            if (cashBook) ViewBag.Balances = await _reports.CashBankBalancesAsync(range.To);
            var empty = new GeneralLedgerDto { From = range.From, To = range.To };
            if (accountId is null) return View("Ledger", empty);
            ViewBag.AccountId = accountId;
            return await Run(() => _reports.GeneralLedgerAsync(accountId.Value, range.From, range.To), empty, "Ledger");
        }

        private async Task<DateRangeDto> RangeAsync(DateTime? from, DateTime? to)
        {
            var def = await _reports.DefaultRangeAsync();
            return new DateRangeDto { From = (from ?? def.From).Date, To = (to ?? def.To).Date };
        }

        /// <summary>Runs a report; a rule violation (e.g. end before start) is shown on the page instead of failing it.</summary>
        private async Task<IActionResult> Run<T>(Func<Task<T>> report, T fallback, string? view = null)
        {
            try { return View(view, await report()); }
            catch (AccountingDomainException ex)
            {
                ViewBag.Error = ex.Message;
                return View(view, fallback);
            }
        }
    }
}
