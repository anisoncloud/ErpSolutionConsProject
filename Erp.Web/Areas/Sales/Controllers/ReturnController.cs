using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Security;
using Erp.Modules.Sales.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Sales.Controllers
{
    /// <summary>Sales returns: goods back into stock at the cost they left with, and their credit note, on approval by someone else.</summary>
    [Area("Sales")]
    [Authorize(Policy = SalesPermissions.OrderView)]
    public class ReturnController : Controller
    {
        private readonly ISalesReturnService _returns;

        public ReturnController(ISalesReturnService returns) => _returns = returns;

        [HttpGet]
        public async Task<IActionResult> Index(string? term, CreditStatus? status)
        {
            ViewBag.Term = term;
            ViewBag.Status = status;
            return View(await _returns.ListAsync(term, status));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _returns.GetAsync(id);
            return dto is null ? NotFound() : View(dto);
        }

        private async Task<IActionResult> FormView(ReturnEditDto dto)
        {
            ViewBag.Warehouses = await _returns.ListWarehousesAsync();
            ViewBag.Available = _returns.Available;
            return View("Form", dto);
        }

        [HttpGet, Authorize(Policy = SalesPermissions.ReturnManage)]
        public async Task<IActionResult> Create(int invoiceId)
        {
            try { return await FormView(await _returns.NewForInvoiceAsync(invoiceId)); }
            catch (SalesDomainException ex) { TempData["Error"] = ex.Message; return RedirectToAction("Details", "Invoice", new { id = invoiceId }); }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.ReturnManage)]
        public Task<IActionResult> Create(ReturnEditDto dto) => Save(dto);

        [HttpGet, Authorize(Policy = SalesPermissions.ReturnManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _returns.GetForEditAsync(id);
            return dto is null ? NotFound() : await FormView(dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.ReturnManage)]
        public Task<IActionResult> Edit(int id, ReturnEditDto dto) { dto.Id = id; return Save(dto); }

        private async Task<IActionResult> Save(ReturnEditDto dto)
        {
            try
            {
                var id = await _returns.SaveAsync(dto);
                TempData["Success"] = "Return saved as a draft. Submit it for approval.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (SalesDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                await _returns.FillAsync(dto);
                return await FormView(dto);
            }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.ReturnManage)]
        public Task<IActionResult> Submit(int id) => Act(id, () => _returns.SubmitAsync(id), "Return submitted for approval.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.ReturnManage)]
        public Task<IActionResult> Approve(int id) =>
            Act(id, () => _returns.ApproveAsync(id), "Return approved: the goods are back in stock and its credit note is made. Send both to Accounting from Send to Accounting.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.ReturnManage)]
        public Task<IActionResult> Reject(int id, string reason) => Act(id, () => _returns.RejectAsync(id, reason), "Return sent back to draft.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.ReturnManage)]
        public Task<IActionResult> Cancel(int id, string reason) => Act(id, () => _returns.CancelAsync(id, reason), "Return cancelled.");

        private async Task<IActionResult> Act(int id, Func<Task> action, string success)
        {
            try { await action(); TempData["Success"] = success; }
            catch (SalesDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
