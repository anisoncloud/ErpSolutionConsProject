using System.Text;
using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Security;
using Erp.Modules.Accounting.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Accounting.Controllers
{
    [Area("Accounting")]
    [Authorize(Policy = AccountingPermissions.TaxView)]
    public class TaxController : Controller
    {
        private readonly ITaxService _tax;

        public TaxController(ITaxService tax) => _tax = tax;

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            ViewBag.Policy = _tax.PolicyName;
            return View(await _tax.ListAsync());
        }

        [HttpGet, Authorize(Policy = AccountingPermissions.TaxManage)]
        public async Task<IActionResult> Create()
        {
            await LoadAccountsAsync();
            return View("Form", new TaxCodeDto());
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.TaxManage)]
        public async Task<IActionResult> Create(TaxCodeDto dto)
        {
            dto.Id = 0;
            return await SaveAsync(dto);
        }

        [HttpGet, Authorize(Policy = AccountingPermissions.TaxManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var code = await _tax.GetAsync(id);
            if (code is null) return NotFound();
            await LoadAccountsAsync();
            return View("Form", code);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.TaxManage)]
        public Task<IActionResult> Edit(TaxCodeDto dto) => SaveAsync(dto);

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.TaxManage)]
        public async Task<IActionResult> SetActive(int id, bool active)
        {
            try { await _tax.SetActiveAsync(id, active); }
            catch (AccountingDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public async Task<IActionResult> Summary(DateTime? from, DateTime? to)
        {
            var (f, t) = Range(from, to);
            ViewBag.Policy = _tax.PolicyName;
            return View(await _tax.GetSummaryAsync(f, t));
        }

        [HttpGet]
        public async Task<IActionResult> Register(DateTime? from, DateTime? to, TaxKind? kind)
        {
            var (f, t) = Range(from, to);
            return View(await _tax.GetRegisterAsync(f, t, kind));
        }

        [HttpGet]
        public async Task<IActionResult> RegisterCsv(DateTime? from, DateTime? to, TaxKind? kind)
        {
            var (f, t) = Range(from, to);
            var csv = _tax.RegisterToCsv(await _tax.GetRegisterAsync(f, t, kind));
            return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv", $"tax-register-{f:yyyyMMdd}-{t:yyyyMMdd}.csv");
        }

        private static (DateTime From, DateTime To) Range(DateTime? from, DateTime? to)
        {
            var today = DateTime.Today;
            return (from ?? new DateTime(today.Year, today.Month, 1), to ?? today);
        }

        private async Task<IActionResult> SaveAsync(TaxCodeDto dto)
        {
            try
            {
                await _tax.SaveAsync(dto);
                TempData["Success"] = "Tax code saved.";
                return RedirectToAction(nameof(Index));
            }
            catch (AccountingDomainException ex)
            {
                ModelState.AddModelError(string.Empty, ex.Message);
                await LoadAccountsAsync();
                return View("Form", dto);
            }
        }

        private async Task LoadAccountsAsync() => ViewBag.Accounts = await _tax.GetLedgerAccountsAsync();
    }
}
