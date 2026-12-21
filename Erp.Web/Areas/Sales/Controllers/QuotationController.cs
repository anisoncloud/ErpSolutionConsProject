using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Security;
using Erp.Modules.Sales.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Erp.Web.Models;

namespace Erp.Web.Areas.Sales.Controllers
{
    /// <summary>Sales quotations: price offers that become sales orders when the customer accepts.</summary>
    [Area("Sales")]
    [Authorize(Policy = SalesPermissions.OrderView)]
    public class QuotationController : Controller
    {
        private const int BlankRows = 3;
        private readonly IQuotationService _quotations;
        private readonly ISalesOrderService _orders;
        private readonly IPricingService _pricing;

        public QuotationController(IQuotationService quotations, ISalesOrderService orders, IPricingService pricing)
        {
            _quotations = quotations;
            _orders = orders;
            _pricing = pricing;
        }

        [HttpGet]
        public async Task<IActionResult> Index(string? term, string? status)
        {
            ViewBag.Term = term;
            ViewBag.Status = status;
            return View(await _quotations.ListAsync(term, status));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _quotations.GetAsync(id);
            return dto is null ? NotFound() : View(dto);
        }

        [HttpGet, Authorize(Policy = SalesPermissions.QuotationManage)]
        public async Task<IActionResult> Create(int? customerId)
        {
            var dto = new QuotationEditDto { CustomerId = customerId ?? 0 };
            await FillForm(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.QuotationManage)]
        public Task<IActionResult> Create(QuotationEditDto dto) => Save(dto);

        [HttpGet, Authorize(Policy = SalesPermissions.QuotationManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _quotations.GetForEditAsync(id);
            if (dto is null) return NotFound();
            await FillForm(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.QuotationManage)]
        public Task<IActionResult> Edit(int id, QuotationEditDto dto) { dto.Id = id; return Save(dto); }

        private async Task<IActionResult> Save(QuotationEditDto dto)
        {
            ModelState.IgnoreEmptyLineBoxes();
            try
            {
                var id = await _quotations.SaveAsync(dto);
                TempData["Success"] = "Quotation saved.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (SalesDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                await FillForm(dto);
                return View("Form", dto);
            }
        }

        private async Task FillForm(QuotationEditDto dto)
        {
            ViewBag.Customers = await _orders.ListCustomersAsync();
            ViewBag.Items = await _pricing.ListSellableItemsAsync();
            dto.Lines = dto.Lines.Where(l => l.ProductId != 0).ToList();
            for (var i = 0; i < BlankRows; i++) dto.Lines.Add(new DocumentLineEditDto());
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.QuotationManage)]
        public Task<IActionResult> Send(int id) => Act(id, () => _quotations.SendAsync(id), "Marked as sent to the customer.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.OrderManage)]
        public async Task<IActionResult> Accept(int id)
        {
            try
            {
                var orderId = await _quotations.AcceptAsync(id);
                TempData["Success"] = "Accepted. A draft sales order was made at the quoted prices.";
                return RedirectToAction("Details", "Order", new { id = orderId });
            }
            catch (SalesDomainException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(nameof(Details), new { id });
            }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.QuotationManage)]
        public Task<IActionResult> Reject(int id, string reason) => Act(id, () => _quotations.RejectAsync(id, reason), "Recorded as rejected by the customer.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.QuotationManage)]
        public Task<IActionResult> Cancel(int id, string reason) => Act(id, () => _quotations.CancelAsync(id, reason), "Quotation cancelled.");

        private async Task<IActionResult> Act(int id, Func<Task> action, string success)
        {
            try { await action(); TempData["Success"] = success; }
            catch (SalesDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
