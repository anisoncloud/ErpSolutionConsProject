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
    public class ProductController : Controller
    {
        private readonly IProductCatalogService _catalog;
        public ProductController(IProductCatalogService catalog) => _catalog = catalog;

        [HttpGet]
        public async Task<IActionResult> Index(string? term, int? categoryId)
        {
            ViewBag.Term = term;
            ViewBag.CategoryId = categoryId;
            ViewBag.Categories = await _catalog.ListCategoriesAsync();
            return View(await _catalog.ListProductsAsync(term, categoryId));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id, string? supplierTerm)
        {
            var product = await _catalog.GetProductAsync(id);
            if (product is null) return NotFound();
            ViewBag.Prices = await _catalog.GetPriceHistoryAsync(id);
            ViewBag.VatCodes = await _catalog.ListSalesVatCodesAsync();
            ViewBag.Suppliers = await _catalog.ListProductSuppliersAsync(id);
            ViewBag.SuppliersAvailable = _catalog.SuppliersAvailable;
            ViewBag.SupplierTerm = supplierTerm;
            ViewBag.SupplierOptions = supplierTerm is null ? new List<SupplierOptionDto>() : await _catalog.SearchSuppliersAsync(supplierTerm);
            return View(product);
        }

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.ProductManage)]
        public async Task<IActionResult> Create()
        {
            await Fill();
            return View("Form", new ProductDto());
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.ProductManage)]
        public async Task<IActionResult> Create(ProductDto dto) => await Save(dto);

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.ProductManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _catalog.GetProductAsync(id);
            if (dto is null) return NotFound();
            await Fill();
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.ProductManage)]
        public async Task<IActionResult> Edit(int id, ProductDto dto) { dto.Id = id; return await Save(dto); }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.ProductManage)]
        public async Task<IActionResult> SetActive(int id, bool active)
        {
            try { await _catalog.SetProductActiveAsync(id, active); TempData["Success"] = active ? "Product activated." : "Product deactivated."; }
            catch (PiDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.ProductManage)]
        public async Task<IActionResult> SaveSupplier(SupplierProductDto dto)
        {
            try { await _catalog.SaveProductSupplierAsync(dto); TempData["Success"] = "Supplier saved."; }
            catch (PiDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id = dto.ProductId });
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.ProductManage)]
        public async Task<IActionResult> RemoveSupplier(int id, int productId)
        {
            try { await _catalog.RemoveProductSupplierAsync(id); TempData["Success"] = "Supplier removed."; }
            catch (PiDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id = productId });
        }

        private async Task<IActionResult> Save(ProductDto dto)
        {
            try
            {
                var id = await _catalog.SaveProductAsync(dto);
                TempData["Success"] = "Product saved.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (PiDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                await Fill();
                return View("Form", dto);
            }
        }

        private async Task Fill()
        {
            ViewBag.Categories = await _catalog.ListCategoriesAsync(activeOnly: true);
            ViewBag.Units = await _catalog.ListUnitsAsync(activeOnly: true);
            ViewBag.VatCodes = await _catalog.ListSalesVatCodesAsync();
        }
    }
}
