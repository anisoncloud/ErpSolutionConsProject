using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Security;
using Erp.Modules.PurchaseInventory.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.PurchaseInventory.Controllers
{
    [Area("PurchaseInventory")]
    [Authorize(Policy = PurchaseInventoryPermissions.StockView)]
    public class WarehouseController : Controller
    {
        private readonly IInventoryService _inventory;
        public WarehouseController(IInventoryService inventory) => _inventory = inventory;

        [HttpGet]
        public async Task<IActionResult> Index(int? edit)
        {
            var warehouses = await _inventory.ListWarehousesAsync();
            ViewBag.Editing = warehouses.FirstOrDefault(w => w.Id == edit) ?? new WarehouseDto();
            return View(warehouses);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.WarehouseManage)]
        public async Task<IActionResult> Save(WarehouseDto dto)
        {
            try { await _inventory.SaveWarehouseAsync(dto); TempData["Success"] = "Warehouse saved."; }
            catch (PiDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Index));
        }
    }
}
