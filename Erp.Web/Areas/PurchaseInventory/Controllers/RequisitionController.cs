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
    /// <summary>Purchase requisitions: request, approve (by someone else), turn into purchase orders.</summary>
    [Area("PurchaseInventory")]
    [Authorize(Policy = PurchaseInventoryPermissions.PrView)]
    public class RequisitionController : Controller
    {
        private const int BlankRows = 3;
        private readonly IPurchasingService _purchasing;
        private readonly IProductCatalogService _catalog;

        public RequisitionController(IPurchasingService purchasing, IProductCatalogService catalog)
        {
            _purchasing = purchasing;
            _catalog = catalog;
        }

        [HttpGet]
        public async Task<IActionResult> Index(RequisitionStatus? status, string? term)
        {
            ViewBag.Status = status;
            ViewBag.Term = term;
            return View(await _purchasing.ListRequisitionsAsync(status, term));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _purchasing.GetRequisitionAsync(id);
            if (dto is null) return NotFound();
            ViewBag.Suppliers = await _purchasing.ListSuppliersAsync();
            return View(dto);
        }

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.PrManage)]
        public async Task<IActionResult> Create()
        {
            var dto = new RequisitionEditDto();
            await FillForm(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PrManage)]
        public async Task<IActionResult> Create(RequisitionEditDto dto) => await Save(dto);

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.PrManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _purchasing.GetRequisitionForEditAsync(id);
            if (dto is null) return NotFound();
            await FillForm(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PrManage)]
        public async Task<IActionResult> Edit(int id, RequisitionEditDto dto) { dto.Id = id; return await Save(dto); }

        private async Task<IActionResult> Save(RequisitionEditDto dto)
        {
            ModelState.IgnoreEmptyLineBoxes();
            try
            {
                var id = await _purchasing.SaveRequisitionAsync(dto);
                TempData["Success"] = "Requisition saved.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (PiDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                await FillForm(dto);
                return View("Form", dto);
            }
        }

        private async Task FillForm(RequisitionEditDto dto)
        {
            ViewBag.Products = await _catalog.ListProductsAsync(null, null, activeOnly: true);
            dto.Lines = dto.Lines.Where(l => l.ProductId != 0).ToList();
            for (var i = 0; i < BlankRows; i++) dto.Lines.Add(new RequisitionLineEditDto());
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PrManage)]
        public Task<IActionResult> Submit(int id) => Act(id, () => _purchasing.SubmitRequisitionAsync(id), "Submitted for approval.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PrApprove)]
        public Task<IActionResult> Approve(int id) => Act(id, () => _purchasing.ApproveRequisitionAsync(id), "Requisition approved.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PrApprove)]
        public Task<IActionResult> Reject(int id, string reason) => Act(id, () => _purchasing.RejectRequisitionAsync(id, reason), "Sent back to the requester.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PrManage)]
        public Task<IActionResult> Cancel(int id, string reason) => Act(id, () => _purchasing.CancelRequisitionAsync(id, reason), "Requisition cancelled.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PoManage)]
        public async Task<IActionResult> CreateOrder(int id, int supplierId)
        {
            try
            {
                var orderId = await _purchasing.CreateOrderFromRequisitionAsync(id, supplierId);
                TempData["Success"] = "Draft purchase order created for the open quantities. Check it, then submit it for approval.";
                return RedirectToAction("Details", "Order", new { id = orderId });
            }
            catch (PiDomainException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(nameof(Details), new { id });
            }
        }

        private async Task<IActionResult> Act(int id, Func<Task> action, string success)
        {
            try { await action(); TempData["Success"] = success; }
            catch (PiDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
