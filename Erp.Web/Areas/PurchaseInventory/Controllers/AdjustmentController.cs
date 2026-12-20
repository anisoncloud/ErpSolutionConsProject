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
    [Area("PurchaseInventory")]
    [Authorize(Policy = PurchaseInventoryPermissions.AdjustmentView)]
    public class AdjustmentController : Controller
    {
        private const int BlankRows = 3;
        private readonly IStockDocumentService _documents;
        private readonly IInventoryService _inventory;
        private readonly IProductCatalogService _catalog;

        public AdjustmentController(IStockDocumentService documents, IInventoryService inventory, IProductCatalogService catalog)
        {
            _documents = documents;
            _inventory = inventory;
            _catalog = catalog;
        }

        [HttpGet]
        public async Task<IActionResult> Index(StockAdjustmentStatus? status, string? term)
        {
            ViewBag.Status = status;
            ViewBag.Term = term;
            return View(await _documents.ListAdjustmentsAsync(status, term));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _documents.GetAdjustmentAsync(id);
            return dto is null ? NotFound() : View(dto);
        }

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.AdjustmentManage)]
        public async Task<IActionResult> Create()
        {
            var dto = new AdjustmentEditDto();
            await FillForm(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.AdjustmentManage)]
        public Task<IActionResult> Create(AdjustmentEditDto dto) { dto.Id = 0; return Save(dto); }

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.AdjustmentManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _documents.GetAdjustmentForEditAsync(id);
            if (dto is null) return NotFound();
            await FillForm(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.AdjustmentManage)]
        public Task<IActionResult> Edit(int id, AdjustmentEditDto dto) { dto.Id = id; return Save(dto); }

        private async Task<IActionResult> Save(AdjustmentEditDto dto)
        {
            ModelState.IgnoreEmptyLineBoxes();
            try
            {
                if (!ModelState.IsValid) throw new PiDomainException("Check the quantities, costs and date.");
                var id = await _documents.SaveAdjustmentAsync(dto);
                TempData["Success"] = "Adjustment saved. Stock changes only after approval.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (PiDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                await FillForm(dto);
                return View("Form", dto);
            }
        }

        private async Task FillForm(AdjustmentEditDto dto)
        {
            ViewBag.Warehouses = await _inventory.ListWarehousesAsync(activeOnly: true);
            ViewBag.Products = (await _catalog.ListProductsAsync(null, null, activeOnly: true)).Where(p => p.IsStocked).ToList();
            dto.Lines = (dto.Lines ?? new()).Where(l => l.ProductId != 0).ToList();
            for (var i = 0; i < BlankRows; i++) dto.Lines.Add(new AdjustmentLineEditDto());
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.AdjustmentManage)]
        public Task<IActionResult> Submit(int id) => Act(id, () => _documents.SubmitAdjustmentAsync(id), "Submitted for approval.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.AdjustmentApprove)]
        public Task<IActionResult> Approve(int id) => Act(id, () => _documents.ApproveAdjustmentAsync(id), "Approved: stock is updated.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.AdjustmentApprove)]
        public Task<IActionResult> Reject(int id, string reason) => Act(id, () => _documents.RejectAdjustmentAsync(id, reason), "Sent back.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.AdjustmentManage)]
        public Task<IActionResult> Cancel(int id, string reason) => Act(id, () => _documents.CancelAdjustmentAsync(id, reason), "Adjustment cancelled.");

        private async Task<IActionResult> Act(int id, Func<Task> action, string success)
        {
            try { await action(); TempData["Success"] = success; }
            catch (PiDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
