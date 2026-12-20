using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Security;
using Erp.Modules.PurchaseInventory.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Erp.Web.Models;

namespace Erp.Web.Areas.PurchaseInventory.Controllers
{
    /// <summary>Purchase orders and order tracking.</summary>
    [Area("PurchaseInventory")]
    [Authorize(Policy = PurchaseInventoryPermissions.PoView)]
    public class OrderController : Controller
    {
        private const int BlankRows = 3;
        private readonly IPurchasingService _purchasing;
        private readonly IProductCatalogService _catalog;

        public OrderController(IPurchasingService purchasing, IProductCatalogService catalog)
        {
            _purchasing = purchasing;
            _catalog = catalog;
        }

        [HttpGet]
        public async Task<IActionResult> Index(PurchaseOrderStatus? status, string? term, OrderFilter filter = OrderFilter.All)
        {
            ViewBag.Status = status;
            ViewBag.Term = term;
            ViewBag.Filter = filter;
            return View(await _purchasing.ListOrdersAsync(status, term, filter));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _purchasing.GetOrderAsync(id);
            return dto is null ? NotFound() : View(dto);
        }

        [HttpGet]
        public async Task<IActionResult> Print(int id)
        {
            var dto = await _purchasing.GetOrderAsync(id);
            return dto is null ? NotFound() : View(dto);
        }

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.PoManage)]
        public async Task<IActionResult> Create()
        {
            var dto = new OrderEditDto();
            await FillForm(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PoManage)]
        public async Task<IActionResult> Create(OrderEditDto dto) => await Save(dto);

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.PoManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _purchasing.GetOrderForEditAsync(id);
            if (dto is null) return NotFound();
            await FillForm(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PoManage)]
        public async Task<IActionResult> Edit(int id, OrderEditDto dto) { dto.Id = id; return await Save(dto); }

        private async Task<IActionResult> Save(OrderEditDto dto)
        {
            ModelState.IgnoreEmptyLineBoxes();
            try
            {
                var id = await _purchasing.SaveOrderAsync(dto);
                TempData["Success"] = "Purchase order saved.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (PiDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                await FillForm(dto);
                return View("Form", dto);
            }
        }

        private async Task FillForm(OrderEditDto dto)
        {
            ViewBag.Products = await _catalog.ListProductsAsync(null, null, activeOnly: true);
            ViewBag.Suppliers = await _purchasing.ListSuppliersAsync();
            dto.Lines = dto.Lines.Where(l => l.ProductId != 0).ToList();
            for (var i = 0; i < BlankRows; i++) dto.Lines.Add(new OrderLineEditDto());
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PoManage)]
        public async Task<IActionResult> FromRfq(int rfqId)
        {
            try
            {
                var id = await _purchasing.CreateOrderFromRfqAsync(rfqId);
                TempData["Success"] = "Draft purchase order created from the selected quotation.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (PiDomainException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction("Details", "Rfq", new { id = rfqId });
            }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PoManage)]
        public Task<IActionResult> Submit(int id) => Act(id, () => _purchasing.SubmitOrderAsync(id), "Submitted for approval.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PoApprove)]
        public Task<IActionResult> Approve(int id) => Act(id, () => _purchasing.ApproveOrderAsync(id), "Order approved.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PoApprove)]
        public Task<IActionResult> Reject(int id, string reason) => Act(id, () => _purchasing.RejectOrderAsync(id, reason), "Sent back to the buyer.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PoManage)]
        public Task<IActionResult> MarkSent(int id) => Act(id, () => _purchasing.MarkOrderSentAsync(id), "Marked as sent to the supplier.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PoManage)]
        public Task<IActionResult> Cancel(int id, string reason) => Act(id, () => _purchasing.CancelOrderAsync(id, reason), "Order cancelled.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PoManage)]
        public Task<IActionResult> Close(int id, string reason) => Act(id, () => _purchasing.CloseOrderAsync(id, reason), "Order closed.");

        private async Task<IActionResult> Act(int id, Func<Task> action, string success)
        {
            try { await action(); TempData["Success"] = success; }
            catch (PiDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
