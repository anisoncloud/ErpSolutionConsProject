using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Security;
using Erp.Modules.Sales.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Sales.Controllers
{
    /// <summary>Credit notes against a posted invoice: draft, submitted, approved by someone else; the credit left over is matched later.</summary>
    [Area("Sales")]
    [Authorize(Policy = SalesPermissions.OrderView)]
    public class CreditNoteController : Controller
    {
        private readonly ICreditNoteService _notes;

        public CreditNoteController(ICreditNoteService notes) => _notes = notes;

        [HttpGet]
        public async Task<IActionResult> Index(string? term, CreditStatus? status)
        {
            ViewBag.Term = term;
            ViewBag.Status = status;
            return View(await _notes.ListAsync(term, status));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _notes.GetAsync(id);
            return dto is null ? NotFound() : View(dto);
        }

        [HttpGet, Authorize(Policy = SalesPermissions.ReturnManage)]
        public async Task<IActionResult> Create(int invoiceId)
        {
            try { return View("Form", await _notes.NewForInvoiceAsync(invoiceId)); }
            catch (SalesDomainException ex) { TempData["Error"] = ex.Message; return RedirectToAction("Details", "Invoice", new { id = invoiceId }); }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.ReturnManage)]
        public Task<IActionResult> Create(CreditNoteEditDto dto) => Save(dto);

        [HttpGet, Authorize(Policy = SalesPermissions.ReturnManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _notes.GetForEditAsync(id);
            return dto is null ? NotFound() : View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.ReturnManage)]
        public Task<IActionResult> Edit(int id, CreditNoteEditDto dto) { dto.Id = id; return Save(dto); }

        private async Task<IActionResult> Save(CreditNoteEditDto dto)
        {
            try
            {
                var id = await _notes.SaveAsync(dto);
                TempData["Success"] = "Credit note saved as a draft. Submit it for approval.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (SalesDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                await _notes.FillAsync(dto);
                return View("Form", dto);
            }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.ReturnManage)]
        public Task<IActionResult> Submit(int id) => Act(id, () => _notes.SubmitAsync(id), "Credit note submitted for approval.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.ReturnManage)]
        public Task<IActionResult> Approve(int id) => Act(id, () => _notes.ApproveAsync(id), "Credit note approved. Send it to Accounting from Send to Accounting.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.ReturnManage)]
        public Task<IActionResult> Reject(int id, string reason) => Act(id, () => _notes.RejectAsync(id, reason), "Credit note sent back to draft.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.ReturnManage)]
        public Task<IActionResult> Cancel(int id, string reason) => Act(id, () => _notes.CancelAsync(id, reason), "Credit note cancelled.");

        [HttpGet, Authorize(Policy = SalesPermissions.ReturnManage)]
        public async Task<IActionResult> Match(int id)
        {
            try { return View(await _notes.NewMatchAsync(id)); }
            catch (SalesDomainException ex) { TempData["Error"] = ex.Message; return RedirectToAction(nameof(Details), new { id }); }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.ReturnManage)]
        public async Task<IActionResult> Match(int id, CreditMatchFormDto dto)
        {
            try
            {
                await _notes.MatchAsync(id, dto.Matches);
                TempData["Success"] = "The credit was used against the invoices.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (SalesDomainException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(nameof(Match), new { id });
            }
        }

        private async Task<IActionResult> Act(int id, Func<Task> action, string success)
        {
            try { await action(); TempData["Success"] = success; }
            catch (SalesDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
