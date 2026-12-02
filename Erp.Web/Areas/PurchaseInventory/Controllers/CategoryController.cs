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
    public class CategoryController : Controller
    {
        private readonly IProductCatalogService _catalog;
        public CategoryController(IProductCatalogService catalog) => _catalog = catalog;

        [HttpGet]
        public async Task<IActionResult> Index() => View(await _catalog.ListCategoriesAsync());

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.ProductManage)]
        public async Task<IActionResult> Create(int? parentId)
        {
            await Fill(0);
            return View("Form", new CategoryDto { ParentId = parentId });
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.ProductManage)]
        public async Task<IActionResult> Create(CategoryDto dto) => await Save(dto);

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.ProductManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _catalog.GetCategoryAsync(id);
            if (dto is null) return NotFound();
            await Fill(id);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.ProductManage)]
        public async Task<IActionResult> Edit(int id, CategoryDto dto) { dto.Id = id; return await Save(dto); }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.ProductManage)]
        public async Task<IActionResult> SetActive(int id, bool active)
        {
            try { await _catalog.SetCategoryActiveAsync(id, active); TempData["Success"] = active ? "Category activated." : "Category deactivated."; }
            catch (PiDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Index));
        }

        private async Task<IActionResult> Save(CategoryDto dto)
        {
            try
            {
                await _catalog.SaveCategoryAsync(dto);
                TempData["Success"] = "Category saved.";
                return RedirectToAction(nameof(Index));
            }
            catch (PiDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                await Fill(dto.Id);
                return View("Form", dto);
            }
        }

        // The parent list leaves out the category being edited; the service also refuses cycles.
        private async Task Fill(int editingId) =>
            ViewBag.Parents = (await _catalog.ListCategoriesAsync(activeOnly: true)).Where(c => c.Id != editingId).ToList();
    }
}
