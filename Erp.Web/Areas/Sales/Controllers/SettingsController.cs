using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Security;
using Erp.Modules.Sales.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Sales.Controllers
{
    /// <summary>The accounts sales post to and the default VAT code.</summary>
    [Area("Sales")]
    [Authorize(Policy = SalesPermissions.PostingManage)]
    public class SettingsController : Controller
    {
        private readonly ISalesSettingsService _settings;

        public SettingsController(ISalesSettingsService settings) => _settings = settings;

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            await FillListsAsync();
            return View(await _settings.GetAsync());
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Index(SalesSettingsDto dto)
        {
            try
            {
                await _settings.SaveAsync(dto);
                TempData["Success"] = "Sales settings saved.";
                return RedirectToAction(nameof(Index));
            }
            catch (SalesDomainException ex)
            {
                ModelState.Clear();
                ModelState.AddModelError("", ex.Message);
                await FillListsAsync();
                return View(dto);
            }
        }

        private async Task FillListsAsync()
        {
            ViewBag.Available = _settings.Available;
            ViewBag.Accounts = await _settings.ListAccountsAsync();
            ViewBag.VatCodes = await _settings.ListVatCodesAsync();
            ViewBag.CashAccounts = await _settings.ListCashAccountsAsync();
            ViewBag.Parties = await _settings.ListCustomerPartiesAsync();
        }
    }
}
