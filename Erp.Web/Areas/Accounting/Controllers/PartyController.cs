using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Security;
using Erp.Modules.Accounting.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Accounting.Controllers
{
    /// <summary>Customers and suppliers (one controller, <c>kind</c> picks which), their statements and the aging reports.</summary>
    [Area("Accounting")]
    [Authorize(Policy = AccountingPermissions.AccountView)]
    public class PartyController : Controller
    {
        private readonly IPartyService _parties;

        public PartyController(IPartyService parties) => _parties = parties;

        [HttpGet]
        public async Task<IActionResult> Index(PartyKind kind = PartyKind.Customer)
        {
            ViewBag.Kind = kind;
            return View(await _parties.ListAsync(kind));
        }

        [HttpGet, Authorize(Policy = AccountingPermissions.AccountManage)]
        public async Task<IActionResult> Create(PartyKind kind = PartyKind.Customer)
        {
            await LoadControlAccountsAsync(kind);
            return View("Form", new PartyDto { Kind = kind, PaymentTermsDays = 30 });
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.AccountManage)]
        public async Task<IActionResult> Create(PartyDto dto)
        {
            dto.Id = 0;
            return await SaveAsync(dto);
        }

        [HttpGet, Authorize(Policy = AccountingPermissions.AccountManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var party = await _parties.GetAsync(id);
            if (party is null) return NotFound();
            await LoadControlAccountsAsync(party.Kind);
            return View("Form", party);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.AccountManage)]
        public Task<IActionResult> Edit(PartyDto dto) => SaveAsync(dto);

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.AccountManage)]
        public async Task<IActionResult> SetActive(int id, bool active, PartyKind kind)
        {
            try { await _parties.SetActiveAsync(id, active); }
            catch (AccountingDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Index), new { kind });
        }

        [HttpGet]
        public async Task<IActionResult> Statement(int id)
        {
            var statement = await _parties.GetStatementAsync(id);
            return statement is null ? NotFound() : View(statement);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.VoucherPost)]
        public async Task<IActionResult> Allocate(int partyId, ManualAllocationDto dto)
        {
            try
            {
                await _parties.AllocateAsync(dto);
                TempData["Success"] = "Allocated.";
            }
            catch (AccountingDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Statement), new { id = partyId });
        }

        /// <summary>JSON for the voucher form's allocation picker.</summary>
        [HttpGet, Authorize(Policy = AccountingPermissions.VoucherView)]
        public async Task<IActionResult> Outstanding(int partyId) => Json(await _parties.GetOutstandingChargesAsync(partyId));

        [HttpGet, Authorize(Policy = AccountingPermissions.ReportView)]
        public async Task<IActionResult> Aging(PartyKind kind = PartyKind.Customer, DateTime? asOf = null)
        {
            try { return View(await _parties.GetAgingAsync(kind, asOf ?? DateTime.Today)); }
            catch (AccountingDomainException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction("Index", "Dashboard");
            }
        }

        private async Task<IActionResult> SaveAsync(PartyDto dto)
        {
            try
            {
                await _parties.SaveAsync(dto);
                TempData["Success"] = $"{dto.Kind} saved.";
                return RedirectToAction(nameof(Index), new { kind = dto.Kind });
            }
            catch (AccountingDomainException ex)
            {
                ModelState.AddModelError(string.Empty, ex.Message);
                await LoadControlAccountsAsync(dto.Kind);
                return View("Form", dto);
            }
        }

        private async Task LoadControlAccountsAsync(PartyKind kind) => ViewBag.ControlAccounts = await _parties.GetControlAccountsAsync(kind);
    }
}
