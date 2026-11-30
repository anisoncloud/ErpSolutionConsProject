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
    [Authorize(Policy = AccountingPermissions.VoucherView)]
    public class VoucherController : Controller
    {
        private readonly IVoucherService _vouchers;
        private readonly IPartyService _parties;
        private readonly ITaxService _tax;

        public VoucherController(IVoucherService vouchers, IPartyService parties, ITaxService tax)
        {
            _tax = tax;
            _vouchers = vouchers;
            _parties = parties;
        }

        [HttpGet]
        public async Task<IActionResult> Index(VoucherSearchDto criteria) =>
            View(await _vouchers.SearchAsync(criteria));

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var voucher = await _vouchers.GetAsync(id);
            return voucher is null ? NotFound() : View(voucher);
        }

        [HttpGet, Authorize(Policy = AccountingPermissions.VoucherCreate)]
        public async Task<IActionResult> Create(VoucherType type = VoucherType.Journal)
        {
            await LoadAccountsAsync(type);
            var rows = CashVoucherRules.IsCashVoucher(type) ? (type == VoucherType.Contra ? 1 : 2) : 2; // contra has exactly one line
            if (PartyVoucherRules.IsPartyDocument(type)) rows = 1;
            return View(FormFor(type), new VoucherSaveDto
            {
                VoucherType = type,
                Lines = Enumerable.Range(0, rows).Select(_ => new VoucherLineDto()).ToList()
            });
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.VoucherCreate)]
        public async Task<IActionResult> Create(VoucherSaveDto dto)
        {
            dto.Id = 0;
            return await SaveAsync(dto);
        }

        [HttpGet, Authorize(Policy = AccountingPermissions.VoucherEdit)]
        public async Task<IActionResult> Edit(int id)
        {
            var voucher = await _vouchers.GetForEditAsync(id);
            if (voucher is null) return NotFound();
            var detail = await _vouchers.GetAsync(id);
            if (detail is { IsEditable: false })
            {
                TempData["Error"] = $"A {detail.Status} voucher cannot be edited.";
                return RedirectToAction(nameof(Details), new { id });
            }
            await LoadAccountsAsync(voucher.VoucherType);
            if (voucher.Lines.Count == 0) voucher.Lines = new() { new VoucherLineDto() };
            return View(FormFor(voucher.VoucherType), voucher);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.VoucherEdit)]
        public Task<IActionResult> Edit(VoucherSaveDto dto) => SaveAsync(dto);

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.VoucherEdit)]
        public async Task<IActionResult> Delete(int id)
        {
            try
            {
                await _vouchers.DeleteDraftAsync(id);
                TempData["Success"] = "Draft deleted.";
                return RedirectToAction(nameof(Index));
            }
            catch (AccountingDomainException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(nameof(Details), new { id });
            }
        }

        [HttpPost, ValidateAntiForgeryToken]
        public Task<IActionResult> Submit(int id) => WorkflowAsync(id, () => _vouchers.SubmitAsync(id), "Submitted for approval.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.VoucherApprove)]
        public Task<IActionResult> Approve(int id, string? comment) => WorkflowAsync(id, () => _vouchers.ApproveAsync(id, comment), "Approved.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.VoucherApprove)]
        public Task<IActionResult> Reject(int id, string? reason) => WorkflowAsync(id, () => _vouchers.RejectAsync(id, reason), "Rejected and sent back to the maker.");

        [HttpGet, Authorize(Policy = AccountingPermissions.VoucherPost)]
        public async Task<IActionResult> Preview(int id)
        {
            try
            {
                var preview = await _vouchers.PreviewAsync(id);
                ViewBag.Voucher = await _vouchers.GetAsync(id);
                return View(preview);
            }
            catch (AccountingDomainException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(nameof(Details), new { id });
            }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.VoucherPost)]
        public Task<IActionResult> Post(int id) => WorkflowAsync(id, () => _vouchers.PostAsync(id), "Voucher posted to the ledger.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.VoucherReverse)]
        public async Task<IActionResult> Reverse(int id, DateTime? date, string? reason)
        {
            try
            {
                var newId = await _vouchers.ReverseAsync(id, date, reason);
                TempData["Success"] = "Voucher reversed. The reversal voucher is shown below.";
                return RedirectToAction(nameof(Details), new { id = newId });
            }
            catch (AccountingDomainException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(nameof(Details), new { id });
            }
        }

        private async Task<IActionResult> WorkflowAsync(int id, Func<Task> action, string success)
        {
            try
            {
                await action();
                TempData["Success"] = success;
            }
            catch (AccountingDomainException ex)
            {
                TempData["Error"] = ex.Message;
            }
            return RedirectToAction(nameof(Details), new { id });
        }

        private async Task<IActionResult> SaveAsync(VoucherSaveDto dto)
        {
            // drop rows the user left completely blank
            dto.Lines = (dto.Lines ?? new()).Where(l => l.AccountId != 0 || l.Debit != 0 || l.Credit != 0 || l.Amount != 0
                || !string.IsNullOrWhiteSpace(l.Narration)).ToList();
            dto.Allocations = (dto.Allocations ?? new()).Where(a => a.Amount > 0).ToList();
            try
            {
                var id = await _vouchers.SaveDraftAsync(dto);
                TempData["Success"] = "Draft saved.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (AccountingDomainException ex)
            {
                ModelState.AddModelError(string.Empty, ex.Message);
            }
            if (dto.Lines.Count == 0) dto.Lines = new() { new VoucherLineDto(), new VoucherLineDto() };
            await LoadAccountsAsync(dto.VoucherType);
            return View(FormFor(dto.VoucherType), dto);
        }

        private static string FormFor(VoucherType type) =>
            PartyVoucherRules.IsPartyDocument(type) ? "PartyForm" : CashVoucherRules.IsCashVoucher(type) ? "CashForm" : "Form";

        private async Task LoadAccountsAsync(VoucherType type)
        {
            ViewBag.Accounts = await _vouchers.GetPostingAccountsAsync();
            if (PartyVoucherRules.IsPartyDocument(type)) ViewBag.TaxCodes = await _tax.ListAsync(activeOnly: true);
            if (PartyVoucherRules.IsPartyDocument(type) || PartyVoucherRules.CanSettle(type))
                ViewBag.Parties = await _parties.ListAsync(PartyVoucherRules.KindFor(type), activeOnly: true);
        }
    }
}
