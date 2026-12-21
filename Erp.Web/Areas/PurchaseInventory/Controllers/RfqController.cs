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
    /// <summary>Request for quotation: draft, send, record and negotiate quotations, compare, award.</summary>
    [Area("PurchaseInventory")]
    [Authorize(Policy = PurchaseInventoryPermissions.RfqView)]
    public class RfqController : Controller
    {
        private const int BlankRows = 3;
        private readonly IProcurementService _procurement;
        private readonly IProductCatalogService _catalog;

        public RfqController(IProcurementService procurement, IProductCatalogService catalog)
        {
            _procurement = procurement;
            _catalog = catalog;
        }

        [HttpGet]
        public async Task<IActionResult> Index(RfqStatus? status, string? term)
        {
            ViewBag.Status = status;
            ViewBag.Term = term;
            return View(await _procurement.ListRfqsAsync(status, term));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _procurement.GetRfqAsync(id);
            return dto is null ? NotFound() : View(dto);
        }

        // ---- create / edit (draft only) ----

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.RfqManage)]
        public async Task<IActionResult> Create()
        {
            var dto = new RfqEditDto();
            await FillForm(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.RfqManage)]
        public async Task<IActionResult> Create(RfqEditDto dto) => await Save(dto);

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.RfqManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _procurement.GetRfqForEditAsync(id);
            if (dto is null) return NotFound();
            await FillForm(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.RfqManage)]
        public async Task<IActionResult> Edit(int id, RfqEditDto dto) { dto.Id = id; return await Save(dto); }

        private async Task<IActionResult> Save(RfqEditDto dto)
        {
            ModelState.IgnoreEmptyLineBoxes();
            try
            {
                var id = await _procurement.SaveRfqAsync(dto);
                TempData["Success"] = "RFQ saved.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (PiDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                await FillForm(dto);
                return View("Form", dto);
            }
        }

        private async Task FillForm(RfqEditDto dto)
        {
            ViewBag.Products = await _catalog.ListProductsAsync(null, null, activeOnly: true);
            ViewBag.Suppliers = await _procurement.ListSuppliersAsync();
            ViewBag.SuppliersAvailable = _procurement.SuppliersAvailable;
            dto.Lines = dto.Lines.Where(l => l.ProductId != 0).ToList();
            for (var i = 0; i < BlankRows; i++) dto.Lines.Add(new RfqLineEditDto { Quantity = 1 });
        }

        // ---- status changes ----

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.RfqManage)]
        public Task<IActionResult> Send(int id) => Act(id, () => _procurement.SendAsync(id), "RFQ sent. Suppliers can now be quoted.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.RfqManage)]
        public Task<IActionResult> Close(int id) => Act(id, () => _procurement.CloseAsync(id), "RFQ closed to new quotations.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.RfqManage)]
        public Task<IActionResult> Cancel(int id, string reason) => Act(id, () => _procurement.CancelAsync(id, reason), "RFQ cancelled.");

        private async Task<IActionResult> Act(int id, Func<Task> action, string success)
        {
            try { await action(); TempData["Success"] = success; }
            catch (PiDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }

        // ---- quotations and negotiation ----

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.RfqManage)]
        public async Task<IActionResult> Quotation(int id, int? quotationId, int? supplierId)
        {
            var dto = await _procurement.GetQuotationAsync(id, quotationId, supplierId);
            return dto is null ? NotFound() : View(dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.RfqManage)]
        // [FromRoute]: the form posts the quotation's own "Id" (0 for a new one), and form values win over route values, so a plain
        // "int id" would get the quotation id instead of the RFQ id.
        public async Task<IActionResult> Quotation([FromRoute] int id, QuotationEditDto dto)
        {
            dto.RfqId = id;
            try
            {
                await _procurement.SaveQuotationAsync(dto);
                TempData["Success"] = "Quotation saved.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (PiDomainException ex)
            {
                // Show the form again with what was typed; labels and the log are not posted, so reload them.
                var fresh = await _procurement.GetQuotationAsync(id, dto.Id == 0 ? null : dto.Id, dto.SupplierId);
                if (fresh is null)
                {
                    TempData["Error"] = ex.Message;
                    return RedirectToAction(nameof(Details), new { id });
                }
                for (var i = 0; i < fresh.Lines.Count && i < dto.Lines.Count; i++)
                {
                    fresh.Lines[i].UnitPrice = dto.Lines[i].UnitPrice;
                    fresh.Lines[i].Quantity = dto.Lines[i].Quantity;
                    fresh.Lines[i].Remarks = dto.Lines[i].Remarks;
                }
                fresh.Reference = dto.Reference; fresh.QuotationDate = dto.QuotationDate; fresh.ValidUntil = dto.ValidUntil;
                fresh.PaymentTermsDays = dto.PaymentTermsDays; fresh.LeadTimeDays = dto.LeadTimeDays; fresh.Notes = dto.Notes;
                ModelState.Clear();
                ModelState.AddModelError("", ex.Message);
                return View(fresh);
            }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.RfqManage)]
        public async Task<IActionResult> Note(int id, int quotationId, string text)
        {
            try { await _procurement.AddNegotiationNoteAsync(id, quotationId, text); TempData["Success"] = "Note added."; }
            catch (PiDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Quotation), new { id, quotationId });
        }

        // ---- comparison and award ----

        [HttpGet]
        public async Task<IActionResult> Compare(int id)
        {
            var dto = await _procurement.GetComparisonAsync(id);
            if (dto is null) return NotFound();
            ViewBag.Rfq = await _procurement.GetRfqAsync(id);
            return View(dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.RfqAward)]
        public async Task<IActionResult> Award(int id, int quotationId, string reason)
        {
            try
            {
                await _procurement.AwardAsync(id, quotationId, reason);
                TempData["Success"] = "Supplier selected. The other quotations were rejected.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (PiDomainException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(nameof(Compare), new { id });
            }
        }
    }
}
