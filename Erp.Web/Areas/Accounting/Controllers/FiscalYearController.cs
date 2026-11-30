using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Security;
using Erp.Modules.Accounting.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Accounting.Controllers
{
    [Area("Accounting")]
    [Authorize(Policy = AccountingPermissions.PeriodView)]
    public class FiscalYearController : Controller
    {
        private readonly IFiscalYearService _years;

        public FiscalYearController(IFiscalYearService years) => _years = years;

        [HttpGet]
        public async Task<IActionResult> Index() => View(await _years.ListAsync());

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.PeriodManage)]
        public async Task<IActionResult> Create(string name, DateTime startMonth)
        {
            try
            {
                var id = await _years.CreateAsync(name, startMonth);
                TempData["Success"] = "Fiscal year created with 12 monthly periods.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (AccountingDomainException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(nameof(Index));
            }
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var year = await _years.GetAsync(id);
            return year is null ? NotFound() : View(year);
        }

        [HttpGet, Authorize(Policy = AccountingPermissions.YearClose)]
        public async Task<IActionResult> Close(int id, int? retainedEarningsAccountId)
        {
            var preview = await _years.PreviewClosingAsync(id, retainedEarningsAccountId);
            return preview is null ? NotFound() : View(preview);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.YearClose)]
        public async Task<IActionResult> Close(int id, int retainedEarningsAccountId, string? confirm)
        {
            try
            {
                var voucherId = await _years.CloseYearAsync(id, retainedEarningsAccountId);
                TempData["Success"] = "Fiscal year closed. All its periods are hard-locked.";
                return RedirectToAction("Details", "Voucher", new { id = voucherId });
            }
            catch (AccountingDomainException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(nameof(Close), new { id, retainedEarningsAccountId });
            }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.PeriodManage)]
        public Task<IActionResult> SoftClose(int id, int periodId) =>
            RunAsync(id, () => _years.SoftCloseAsync(periodId), "Period soft-closed.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.PeriodManage)]
        public Task<IActionResult> HardLock(int id, int periodId) =>
            RunAsync(id, () => _years.HardLockAsync(periodId), "Period hard-locked.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.PeriodReopen)]
        public Task<IActionResult> Reopen(int id, int periodId, string? reason) =>
            RunAsync(id, () => _years.ReopenAsync(periodId, reason), "Period reopened.");

        private async Task<IActionResult> RunAsync(int yearId, Func<Task> action, string successMessage)
        {
            try
            {
                await action();
                TempData["Success"] = successMessage;
            }
            catch (AccountingDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id = yearId });
        }
    }
}
