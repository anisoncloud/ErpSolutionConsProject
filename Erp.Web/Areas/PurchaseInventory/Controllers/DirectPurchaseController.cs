using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Security;
using Erp.Modules.PurchaseInventory.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Erp.Web.Areas.PurchaseInventory.Controllers
{
    [Area("PurchaseInventory")]
    [Authorize(Policy = PurchaseInventoryPermissions.DirectPurchaseView)]
    public class DirectPurchaseController : Controller
    {
        private readonly IDirectPurchaseService _purchases;
        public DirectPurchaseController(IDirectPurchaseService purchases) => _purchases = purchases;

        [HttpGet]
        public async Task<IActionResult> Index(DirectPurchaseStatus? status, string? term, int? projectId, DateTime? from, DateTime? to)
        {
            ViewBag.Status = status;
            ViewBag.Term = term;
            ViewBag.ProjectId = projectId;
            ViewBag.From = from;
            ViewBag.To = to;
            ViewBag.Options = await _purchases.GetFormOptionsAsync();
            return View(await _purchases.ListAsync(status, term, projectId, from, to));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _purchases.GetAsync(id);
            return dto is null ? NotFound() : View(dto);
        }

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.DirectPurchaseManage)]
        public async Task<IActionResult> Create(int? projectId)
        {
            var dto = new DirectPurchaseEditDto { ProjectId = projectId };
            await FillForm(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.DirectPurchaseManage)]
        public Task<IActionResult> Create(DirectPurchaseEditDto dto, bool post = false) { dto.Id = 0; return Save(dto, post); }

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.DirectPurchaseManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _purchases.GetForEditAsync(id);
            if (dto is null) return NotFound();
            await FillForm(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.DirectPurchaseManage)]
        public Task<IActionResult> Edit(int id, DirectPurchaseEditDto dto, bool post = false) { dto.Id = id; return Save(dto, post); }

        private async Task<IActionResult> Save(DirectPurchaseEditDto dto, bool post)
        {
            IgnoreBlankLineErrors(dto);
            int id;
            try
            {
                // A box that did not parse would otherwise be saved as zero.
                if (!ModelState.IsValid) throw new PiDomainException("Check the quantities, prices and the date.");
                id = await _purchases.SaveAsync(dto);
            }
            catch (PiDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                await FillForm(dto);
                return View("Form", dto);
            }

            if (!post)
            {
                TempData["Success"] = "Purchase saved as a draft. Post it to put the goods into stock.";
                return RedirectToAction(nameof(Details), new { id });
            }
            // "Save and post" is two steps; if posting is refused, the draft stays saved.
            try
            {
                await _purchases.PostAsync(id);
                TempData["Success"] = "Purchase saved and posted: the goods are in stock.";
            }
            catch (PiDomainException ex) { TempData["Error"] = "Saved as a draft, but not posted: " + ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }

        // Rows left on "none" are skipped, so their boxes do not matter. On a product row an empty
        // Rate means 0 and an empty Quantity is reported by the service ("must be greater than zero").
        // Text that is not a number still fails, so it is never saved as zero by mistake.
        private void IgnoreBlankLineErrors(DirectPurchaseEditDto dto)
        {
            var lines = dto.Lines ?? new();
            for (var i = 0; i < lines.Count; i++)
            {
                var prefix = $"Lines[{i}].";
                foreach (var key in ModelState.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
                {
                    var entry = ModelState[key]!;
                    if (lines[i].ProductId == 0 || string.IsNullOrWhiteSpace(entry.AttemptedValue))
                    {
                        entry.Errors.Clear();
                        entry.ValidationState = ModelValidationState.Valid;
                    }
                }
            }
        }

        private async Task FillForm(DirectPurchaseEditDto dto)
        {
            ViewBag.Options = await _purchases.GetFormOptionsAsync();
            dto.Lines = (dto.Lines ?? new()).Where(l => l.ProductId != 0).ToList();
            // One entry row to start; the form adds/removes rows on the page.
            if (dto.Lines.Count == 0) dto.Lines.Add(new DirectPurchaseLineEditDto());
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.DirectPurchasePost)]
        public Task<IActionResult> Post(int id) => Act(id, () => _purchases.PostAsync(id), "Posted: the goods are in stock.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.DirectPurchaseManage)]
        public Task<IActionResult> Cancel(int id, string reason) => Act(id, () => _purchases.CancelAsync(id, reason), "Purchase cancelled.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.DirectPurchasePost)]
        public Task<IActionResult> Reverse(int id, string reason) => Act(id, () => _purchases.ReverseAsync(id, reason), "Purchase reversed: the goods are out of stock again.");

        private async Task<IActionResult> Act(int id, Func<Task> action, string success)
        {
            try { await action(); TempData["Success"] = success; }
            catch (PiDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
