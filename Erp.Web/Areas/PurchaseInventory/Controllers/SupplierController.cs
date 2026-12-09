using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Security;
using Erp.Modules.PurchaseInventory.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.PurchaseInventory.Controllers
{
    /// <summary>The supplier directory: prospects and suppliers with their contacts.</summary>
    [Area("PurchaseInventory")]
    [Authorize(Policy = PurchaseInventoryPermissions.SupplierView)]
    public class SupplierController : Controller
    {
        private const int BlankContacts = 2;
        private readonly ISupplierDirectoryService _directory;
        public SupplierController(ISupplierDirectoryService directory) => _directory = directory;

        [HttpGet]
        public async Task<IActionResult> Index(string? term, SupplierStage? stage, bool inactive = false)
        {
            ViewBag.Term = term;
            ViewBag.Stage = stage;
            ViewBag.Inactive = inactive;
            ViewBag.AccountingAvailable = _directory.AccountingAvailable;
            return View(await _directory.ListAsync(term, stage, inactive));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _directory.GetAsync(id);
            return dto is null ? NotFound() : View(dto);
        }

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.SupplierManage)]
        public IActionResult Create()
        {
            var dto = new SupplierEditDto();
            Pad(dto);
            return View("Form", dto);
        }

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.SupplierManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _directory.GetForEditAsync(id);
            if (dto is null) return NotFound();
            Pad(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.SupplierManage)]
        public async Task<IActionResult> Save(SupplierEditDto dto)
        {
            try
            {
                var id = await _directory.SaveAsync(dto);
                TempData["Success"] = "Supplier saved.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (PiDomainException ex)
            {
                ModelState.AddModelError(string.Empty, ex.Message);
                Pad(dto);
                return View("Form", dto);
            }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.SupplierManage)]
        public async Task<IActionResult> SetActive(int id, bool active)
        {
            try { await _directory.SetActiveAsync(id, active); TempData["Success"] = active ? "Supplier activated." : "Supplier deactivated."; }
            catch (PiDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.SupplierManage)]
        public async Task<IActionResult> Import()
        {
            try
            {
                var r = await _directory.ImportFromAccountingAsync();
                TempData["Success"] = $"Imported {r.Imported} supplier(s) from Accounting; {r.Skipped} already in the directory.";
                if (r.Messages.Count > 0) TempData["Error"] = string.Join(" ", r.Messages.Take(10));
            }
            catch (PiDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Index));
        }

        private static void Pad(SupplierEditDto dto)
        {
            dto.Contacts.RemoveAll(c => string.IsNullOrWhiteSpace(c.Name));
            for (var i = 0; i < BlankContacts; i++) dto.Contacts.Add(new SupplierContactDto());
        }
    }
}
