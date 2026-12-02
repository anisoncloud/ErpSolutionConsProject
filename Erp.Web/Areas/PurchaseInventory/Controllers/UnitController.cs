using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Security;
using Erp.Modules.PurchaseInventory.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.PurchaseInventory.Controllers
{
    [Area("PurchaseInventory")]
    [Authorize(Policy = PurchaseInventoryPermissions.ProductView)]
    public class UnitController : Controller
    {
        private readonly IProductCatalogService _catalog;
        public UnitController(IProductCatalogService catalog) => _catalog = catalog;

        [HttpGet]
        public async Task<IActionResult> Index(int? edit)
        {
            var units = await _catalog.ListUnitsAsync();
            ViewBag.Editing = units.FirstOrDefault(u => u.Id == edit) ?? new UnitOfMeasureDto();
            return View(units);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.ProductManage)]
        public async Task<IActionResult> Save(UnitOfMeasureDto dto)
        {
            try { await _catalog.SaveUnitAsync(dto); TempData["Success"] = "Unit saved."; }
            catch (PiDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Index));
        }
    }
}
