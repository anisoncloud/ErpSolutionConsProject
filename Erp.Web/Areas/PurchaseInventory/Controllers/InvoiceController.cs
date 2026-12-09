using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Security;
using Erp.Modules.PurchaseInventory.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.PurchaseInventory.Controllers
{
    /// <summary>Supplier invoices: enter against receipts, match, approve and send to Accounting.</summary>
    [Area("PurchaseInventory")]
    [Authorize(Policy = PurchaseInventoryPermissions.InvoiceView)]
    public class InvoiceController : Controller
    {
        private readonly ISupplierInvoiceService _invoices;

        public InvoiceController(ISupplierInvoiceService invoices) => _invoices = invoices;

        [HttpGet]
        public async Task<IActionResult> Index(SupplierInvoiceStatus? status, string? term)
        {
            ViewBag.Status = status;
            ViewBag.Term = term;
            return View(await _invoices.ListAsync(status, term));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _invoices.GetAsync(id);
            return dto is null ? NotFound() : View(dto);
        }

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.InvoiceManage)]
        public async Task<IActionResult> Create(int orderId)
        {
            try
            {
                var dto = await _invoices.NewForOrderAsync(orderId);
                await FillForm();
                return View("Form", dto);
            }
            catch (PiDomainException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction("Details", "Order", new { id = orderId });
            }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.InvoiceManage)]
        public Task<IActionResult> Create(InvoiceEditDto dto) { dto.Id = 0; return Save(dto); }

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.InvoiceManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _invoices.GetForEditAsync(id);
            if (dto is null) return NotFound();
            await FillForm();
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.InvoiceManage)]
        public Task<IActionResult> Edit(int id, InvoiceEditDto dto) { dto.Id = id; return Save(dto); }

        private async Task<IActionResult> Save(InvoiceEditDto dto)
        {
            try
            {
                // A box that did not parse would otherwise be saved as zero.
                if (!ModelState.IsValid) throw new PiDomainException("Enter the supplier's invoice number, and check the quantities, prices and dates.");
                var id = await _invoices.SaveAsync(dto);
                TempData["Success"] = "Invoice saved. Check the match, then approve it.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (PiDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                await _invoices.DescribeAsync(dto);
                await FillForm();
                return View("Form", dto);
            }
        }

        private async Task FillForm() => ViewBag.TaxCodes = await _invoices.ListTaxCodesAsync();

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.InvoiceManage)]
        public Task<IActionResult> Approve(int id, string? reason) => Act(id, () => _invoices.ApproveAsync(id, reason), "Invoice approved. Send it to Accounting next.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PostingManage)]
        public Task<IActionResult> Send(int id) => Act(id, () => _invoices.SendAsync(id), "Sent: the draft voucher waits for approval and posting in Accounting.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.InvoiceManage)]
        public Task<IActionResult> Cancel(int id, string reason) => Act(id, () => _invoices.CancelAsync(id, reason), "Invoice cancelled.");

        private async Task<IActionResult> Act(int id, Func<Task> action, string success)
        {
            try { await action(); TempData["Success"] = success; }
            catch (PiDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
