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
    [Authorize(Policy = PurchaseInventoryPermissions.IssueView)]
    public class IssueController : Controller
    {
        private const int BlankRows = 3;
        private readonly IStockDocumentService _documents;
        private readonly IInventoryService _inventory;
        private readonly IProductCatalogService _catalog;

        public IssueController(IStockDocumentService documents, IInventoryService inventory, IProductCatalogService catalog)
        {
            _documents = documents;
            _inventory = inventory;
            _catalog = catalog;
        }

        [HttpGet]
        public async Task<IActionResult> Index(StockIssueStatus? status, string? term, int? projectId)
        {
            ViewBag.Status = status;
            ViewBag.Term = term;
            ViewBag.ProjectId = projectId;
            ViewBag.Projects = await _documents.ListProjectsAsync();
            return View(await _documents.ListIssuesAsync(status, term, projectId));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _documents.GetIssueAsync(id);
            return dto is null ? NotFound() : View(dto);
        }

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.IssueManage)]
        public async Task<IActionResult> Create(int? projectId)
        {
            var dto = new IssueEditDto { ProjectId = projectId };
            await FillForm(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.IssueManage)]
        public Task<IActionResult> Create(IssueEditDto dto) { dto.Id = 0; return Save(dto); }

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.IssueManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _documents.GetIssueForEditAsync(id);
            if (dto is null) return NotFound();
            await FillForm(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.IssueManage)]
        public Task<IActionResult> Edit(int id, IssueEditDto dto) { dto.Id = id; return Save(dto); }

        private async Task<IActionResult> Save(IssueEditDto dto)
        {
            ModelState.IgnoreEmptyLineBoxes();
            try
            {
                // A box that did not parse would otherwise be saved as zero.
                if (!ModelState.IsValid) throw new PiDomainException("Check the quantities and the date.");
                var id = await _documents.SaveIssueAsync(dto);
                TempData["Success"] = "Issue saved. Post it to take the goods out of stock.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (PiDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                await FillForm(dto);
                return View("Form", dto);
            }
        }

        private async Task FillForm(IssueEditDto dto)
        {
            ViewBag.Warehouses = await _inventory.ListWarehousesAsync(activeOnly: true);
            ViewBag.Projects = await _documents.ListProjectsAsync();
            ViewBag.Products = (await _catalog.ListProductsAsync(null, null, activeOnly: true)).Where(p => p.IsStocked).ToList();
            dto.Lines = (dto.Lines ?? new()).Where(l => l.ProductId != 0).ToList();
            for (var i = 0; i < BlankRows; i++) dto.Lines.Add(new IssueLineEditDto());
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.IssuePost)]
        public Task<IActionResult> Post(int id) => Act(id, () => _documents.PostIssueAsync(id), "Posted: the goods are out of stock.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.IssueManage)]
        public Task<IActionResult> Cancel(int id, string reason) => Act(id, () => _documents.CancelIssueAsync(id, reason), "Issue cancelled.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.IssuePost)]
        public Task<IActionResult> Reverse(int id, string reason) => Act(id, () => _documents.ReverseIssueAsync(id, reason), "Issue reversed.");

        private async Task<IActionResult> Act(int id, Func<Task> action, string success)
        {
            try { await action(); TempData["Success"] = success; }
            catch (PiDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
