using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Security;
using Erp.Modules.PurchaseInventory.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.PurchaseInventory.Controllers
{
    /// <summary>Goods receipts: record, inspect, post and reverse.</summary>
    [Area("PurchaseInventory")]
    [Authorize(Policy = PurchaseInventoryPermissions.ReceiptView)]
    public class ReceiptController : Controller
    {
        private readonly IReceivingService _receiving;
        private readonly IInventoryService _inventory;

        public ReceiptController(IReceivingService receiving, IInventoryService inventory)
        {
            _receiving = receiving;
            _inventory = inventory;
        }

        [HttpGet]
        public async Task<IActionResult> Index(GoodsReceiptStatus? status, string? term)
        {
            ViewBag.Status = status;
            ViewBag.Term = term;
            return View(await _receiving.ListAsync(status, term));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _receiving.GetAsync(id);
            return dto is null ? NotFound() : View(dto);
        }

        [HttpGet]
        public async Task<IActionResult> Print(int id)
        {
            var dto = await _receiving.GetAsync(id);
            return dto is null || dto.Status != GoodsReceiptStatus.Posted ? NotFound() : View(dto);
        }

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.ReceiptManage)]
        public async Task<IActionResult> Create(int orderId)
        {
            try
            {
                var dto = await _receiving.NewForOrderAsync(orderId);
                await FillForm();
                return View("Form", dto);
            }
            catch (PiDomainException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction("Details", "Order", new { id = orderId });
            }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.ReceiptManage)]
        public Task<IActionResult> Create(ReceiptEditDto dto) { dto.Id = 0; return Save(dto); }

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.ReceiptManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _receiving.GetForEditAsync(id);
            if (dto is null) return NotFound();
            await FillForm();
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.ReceiptManage)]
        public Task<IActionResult> Edit(int id, ReceiptEditDto dto) { dto.Id = id; return Save(dto); }

        private async Task<IActionResult> Save(ReceiptEditDto dto)
        {
            try
            {
                // A box that did not parse would otherwise be saved as zero.
                if (!ModelState.IsValid) throw new PiDomainException("Check the quantities and the date.");
                var id = await _receiving.SaveAsync(dto);
                TempData["Success"] = "Receipt saved. Inspect the goods before posting.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (PiDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                await _receiving.DescribeAsync(dto);
                await FillForm();
                return View("Form", dto);
            }
        }

        private async Task FillForm() => ViewBag.Warehouses = await _inventory.ListWarehousesAsync(activeOnly: true);

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.ReceiptInspect)]
        public Task<IActionResult> Inspect(InspectionDto dto) => Act(dto.Id, () =>
        {
            if (!ModelState.IsValid) throw new PiDomainException("Check the accepted quantities.");
            return _receiving.InspectAsync(dto);
        }, "Inspection recorded.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.ReceiptPost)]
        public Task<IActionResult> Post(int id) => Act(id, () => _receiving.PostAsync(id), "Posted: stock and the purchase order are updated.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.ReceiptManage)]
        public Task<IActionResult> Cancel(int id, string reason) => Act(id, () => _receiving.CancelAsync(id, reason), "Receipt cancelled.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.ReceiptPost)]
        public Task<IActionResult> Reverse(int id, string reason) => Act(id, () => _receiving.ReverseAsync(id, reason), "Receipt reversed.");

        private async Task<IActionResult> Act(int id, Func<Task> action, string success)
        {
            try { await action(); TempData["Success"] = success; }
            catch (PiDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
