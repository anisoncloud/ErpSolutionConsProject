using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Security;
using Erp.Modules.Sales.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Erp.Web.Models;

namespace Erp.Web.Areas.Sales.Controllers
{
    /// <summary>Sales orders: entered, submitted, approved by someone else (credit check, prospect becomes a customer).</summary>
    [Area("Sales")]
    [Authorize(Policy = SalesPermissions.OrderView)]
    public class OrderController : Controller
    {
        private const int BlankRows = 3;
        private readonly ISalesOrderService _orders;
        private readonly IPricingService _pricing;
        private readonly IDeliveryService _deliveries;
        private readonly ISalesInvoiceService _invoices;

        public OrderController(ISalesOrderService orders, IPricingService pricing, IDeliveryService deliveries, ISalesInvoiceService invoices)
        {
            _orders = orders;
            _pricing = pricing;
            _deliveries = deliveries;
            _invoices = invoices;
        }

        [HttpGet]
        public async Task<IActionResult> Index(string? term, string? status)
        {
            ViewBag.Term = term;
            ViewBag.Status = status;
            return View(await _orders.ListAsync(term, status));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _orders.GetAsync(id);
            if (dto is null) return NotFound();
            ViewBag.Deliveries = await _deliveries.ListForOrderAsync(id);
            ViewBag.Invoices = await _invoices.ListForOrderAsync(id);
            ViewBag.CanInvoice = await _invoices.CanInvoiceAsync(id);
            ViewBag.StockAvailable = _deliveries.Available;
            return View(dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.OrderManage)]
        public Task<IActionResult> Close(int id, string reason) => Act(id, () => _deliveries.CloseOrderAsync(id, reason), "Order closed: the rest will not be delivered.");

        [HttpGet, Authorize(Policy = SalesPermissions.OrderManage)]
        public async Task<IActionResult> Create(int? customerId)
        {
            var dto = new SalesOrderEditDto { CustomerId = customerId ?? 0 };
            await FillForm(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.OrderManage)]
        public Task<IActionResult> Create(SalesOrderEditDto dto) => Save(dto);

        [HttpGet, Authorize(Policy = SalesPermissions.OrderManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _orders.GetForEditAsync(id);
            if (dto is null) return NotFound();
            await FillForm(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.OrderManage)]
        public Task<IActionResult> Edit(int id, SalesOrderEditDto dto) { dto.Id = id; return Save(dto); }

        private async Task<IActionResult> Save(SalesOrderEditDto dto)
        {
            ModelState.IgnoreEmptyLineBoxes();
            try
            {
                var id = await _orders.SaveAsync(dto);
                TempData["Success"] = "Sales order saved.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (SalesDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                await FillForm(dto);
                return View("Form", dto);
            }
        }

        private async Task FillForm(SalesOrderEditDto dto)
        {
            ViewBag.Customers = await _orders.ListCustomersAsync();
            ViewBag.Items = await _pricing.ListSellableItemsAsync();
            dto.Lines = dto.Lines.Where(l => l.ProductId != 0).ToList();
            for (var i = 0; i < BlankRows; i++) dto.Lines.Add(new DocumentLineEditDto());
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.OrderManage)]
        public Task<IActionResult> Submit(int id) => Act(id, () => _orders.SubmitAsync(id), "Submitted for approval.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.OrderApprove)]
        public async Task<IActionResult> Approve(int id)
        {
            try
            {
                var result = await _orders.ApproveAsync(id);
                TempData["Success"] = "Order approved.";
                if (result.Warning is not null) TempData["Warning"] = result.Warning;
            }
            catch (SalesDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.OrderApprove)]
        public Task<IActionResult> Reject(int id, string reason) => Act(id, () => _orders.RejectAsync(id, reason), "Sent back to the person who entered it.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.OrderManage)]
        public Task<IActionResult> Cancel(int id, string reason) => Act(id, () => _orders.CancelAsync(id, reason), "Order cancelled.");

        private async Task<IActionResult> Act(int id, Func<Task> action, string success)
        {
            try { await action(); TempData["Success"] = success; }
            catch (SalesDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
