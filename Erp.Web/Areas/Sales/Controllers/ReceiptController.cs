using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Security;
using Erp.Modules.Sales.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Sales.Controllers
{
    /// <summary>Customer receipts: money in, matched to invoices; what is left is the customer's advance.</summary>
    [Area("Sales")]
    [Authorize(Policy = SalesPermissions.OrderView)]
    public class ReceiptController : Controller
    {
        private readonly ICustomerReceiptService _receipts;

        public ReceiptController(ICustomerReceiptService receipts) => _receipts = receipts;

        [HttpGet]
        public async Task<IActionResult> Index(string? term, CustomerReceiptStatus? status)
        {
            ViewBag.Term = term;
            ViewBag.Status = status;
            return View(await _receipts.ListAsync(term, status));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _receipts.GetAsync(id);
            return dto is null ? NotFound() : View(dto);
        }

        private async Task<IActionResult> FormView(ReceiptEditDto dto)
        {
            ViewBag.Customers = await _receipts.ListCustomersAsync();
            ViewBag.Accounts = await _receipts.ListCashAccountsAsync();
            ViewBag.Available = _receipts.Available;
            return View("Form", dto);
        }

        /// <summary>A new receipt; choosing the customer reloads the form with their unpaid invoices.</summary>
        [HttpGet, Authorize(Policy = SalesPermissions.ReceiptManage)]
        public async Task<IActionResult> Create(int? customerId) => await FormView(await _receipts.NewAsync(customerId));

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.ReceiptManage)]
        public Task<IActionResult> Create(ReceiptEditDto dto) => Save(dto);

        [HttpGet, Authorize(Policy = SalesPermissions.ReceiptManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _receipts.GetForEditAsync(id);
            return dto is null ? NotFound() : await FormView(dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.ReceiptManage)]
        public Task<IActionResult> Edit(int id, ReceiptEditDto dto) { dto.Id = id; return Save(dto); }

        private async Task<IActionResult> Save(ReceiptEditDto dto)
        {
            try
            {
                var id = await _receipts.SaveAsync(dto);
                TempData["Success"] = "Receipt saved as a draft. Post it to apply the matches.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (SalesDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                await _receipts.FillAsync(dto);
                return await FormView(dto);
            }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.ReceiptManage)]
        public Task<IActionResult> Post(int id) => Act(id, () => _receipts.PostAsync(id), "Receipt posted. Send it to Accounting from Send to Accounting.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.ReceiptManage)]
        public Task<IActionResult> Cancel(int id, string reason) => Act(id, () => _receipts.CancelAsync(id, reason), "Receipt cancelled.");

        [HttpGet, Authorize(Policy = SalesPermissions.ReceiptManage)]
        public async Task<IActionResult> Match(int id)
        {
            try { return View(await _receipts.NewMatchAsync(id)); }
            catch (SalesDomainException ex) { TempData["Error"] = ex.Message; return RedirectToAction(nameof(Details), new { id }); }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.ReceiptManage)]
        public async Task<IActionResult> Match(int id, ReceiptMatchFormDto dto)
        {
            try
            {
                await _receipts.MatchAsync(id, dto.Matches);
                TempData["Success"] = "The advance was matched to the invoices.";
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
