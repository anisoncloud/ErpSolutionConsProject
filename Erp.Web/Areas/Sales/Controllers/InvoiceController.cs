using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Security;
using Erp.Modules.Sales.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Sales.Controllers
{
    /// <summary>Sales invoices: delivered goods and ordered services of one order, at the order's prices and VAT.</summary>
    [Area("Sales")]
    [Authorize(Policy = SalesPermissions.OrderView)]
    public class InvoiceController : Controller
    {
        private readonly ISalesInvoiceService _invoices;
        private readonly ICustomerReceiptService _receipts;
        private readonly ICreditNoteService _credits;

        public InvoiceController(ISalesInvoiceService invoices, ICustomerReceiptService receipts, ICreditNoteService credits)
        {
            _invoices = invoices;
            _receipts = receipts;
            _credits = credits;
        }

        [HttpGet]
        public async Task<IActionResult> Index(string? term, SalesInvoiceStatus? status)
        {
            ViewBag.Term = term;
            ViewBag.Status = status;
            return View(await _invoices.ListAsync(term, status));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _invoices.GetAsync(id);
            if (dto is null) return NotFound();
            dto.Payments = await _receipts.ListForInvoiceAsync(id);
            await _credits.FillInvoiceAsync(dto);
            return View(dto);
        }

        [HttpGet, Authorize(Policy = SalesPermissions.InvoiceManage)]
        public async Task<IActionResult> Create(int orderId)
        {
            try { return View("Form", await _invoices.NewForOrderAsync(orderId)); }
            catch (SalesDomainException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction("Details", "Order", new { id = orderId });
            }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.InvoiceManage)]
        public Task<IActionResult> Create(InvoiceEditDto dto) => Save(dto);

        [HttpGet, Authorize(Policy = SalesPermissions.InvoiceManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _invoices.GetForEditAsync(id);
            return dto is null ? NotFound() : View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.InvoiceManage)]
        public Task<IActionResult> Edit(int id, InvoiceEditDto dto) { dto.Id = id; return Save(dto); }

        private async Task<IActionResult> Save(InvoiceEditDto dto)
        {
            try
            {
                var id = await _invoices.SaveAsync(dto);
                TempData["Success"] = "Invoice saved as a draft. Post it to bill the customer.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (SalesDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                await _invoices.FillAsync(dto);
                return View("Form", dto);
            }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.InvoicePost)]
        public Task<IActionResult> Post(int id) => Act(id, () => _invoices.PostAsync(id), "Invoice posted. Send it to Accounting from Send to Accounting.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.InvoiceManage)]
        public Task<IActionResult> Cancel(int id, string reason) => Act(id, () => _invoices.CancelAsync(id, reason), "Invoice cancelled.");

        private async Task<IActionResult> Act(int id, Func<Task> action, string success)
        {
            try { await action(); TempData["Success"] = success; }
            catch (SalesDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
