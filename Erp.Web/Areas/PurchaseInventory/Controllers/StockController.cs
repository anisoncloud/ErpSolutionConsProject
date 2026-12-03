using Erp.Modules.PurchaseInventory.Security;
using Erp.Modules.PurchaseInventory.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.PurchaseInventory.Controllers
{
    /// <summary>Stock on hand and the movements of one product.</summary>
    [Area("PurchaseInventory")]
    [Authorize(Policy = PurchaseInventoryPermissions.StockView)]
    public class StockController : Controller
    {
        private readonly IInventoryService _inventory;
        public StockController(IInventoryService inventory) => _inventory = inventory;

        [HttpGet]
        public async Task<IActionResult> Index(int? warehouseId, string? term)
        {
            ViewBag.WarehouseId = warehouseId;
            ViewBag.Term = term;
            ViewBag.Warehouses = await _inventory.ListWarehousesAsync();
            return View(await _inventory.ListBalancesAsync(warehouseId, term));
        }

        [HttpGet]
        public async Task<IActionResult> Card(int productId, int? warehouseId)
        {
            var dto = await _inventory.GetStockCardAsync(productId, warehouseId);
            return dto is null ? NotFound() : View(dto);
        }
    }
}
