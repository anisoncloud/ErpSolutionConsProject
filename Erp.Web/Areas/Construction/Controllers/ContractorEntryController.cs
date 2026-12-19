using Erp.Modules.Construction.DTOs;
using Erp.Modules.Construction.Entities;
using Erp.Modules.Construction.Enums;
using Erp.Modules.Construction.Security;
using Erp.Modules.Construction.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Construction.Controllers
{
    /// <summary>Contractor bills and payments.</summary>
    [Area("Construction")]
    [Authorize(Policy = ConstructionPermissions.ContractorView)]
    public class ContractorEntryController : Controller
    {
        private readonly IContractorService _contractors;
        public ContractorEntryController(IContractorService contractors) => _contractors = contractors;

        [HttpGet]
        public async Task<IActionResult> Index(ContractorTransactionKind? kind, int? projectId, int? contractorId, ContractorTransactionStatus? status,
            DateTime? from, DateTime? to)
        {
            ViewBag.Kind = kind;
            ViewBag.ProjectId = projectId;
            ViewBag.ContractorId = contractorId;
            ViewBag.Status = status;
            ViewBag.From = from;
            ViewBag.To = to;
            ViewBag.Options = await _contractors.WorkOrderOptionsAsync(projectId, contractorId);
            return View(await _contractors.ListTransactionsAsync(kind, projectId, contractorId, status, from, to));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var t = await _contractors.GetTransactionAsync(id);
            return t is null ? NotFound() : View(t);
        }

        [HttpGet, Authorize(Policy = ConstructionPermissions.ContractorManage)]
        public async Task<IActionResult> Create(ContractorTransactionKind kind, int? workOrderId)
        {
            var dto = new ContractorTransactionDto { Kind = kind, WorkOrderId = workOrderId ?? 0 };
            await FillForm(dto);
            var o = (ContractorTransactionFormOptions)ViewBag.Options;
            if (kind == ContractorTransactionKind.Payment && o.CashAccounts.Count == 1) dto.PaymentAccountCode = o.CashAccounts[0].Code;
            return View("Form", dto);
        }

        [HttpGet, Authorize(Policy = ConstructionPermissions.ContractorManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _contractors.GetTransactionAsync(id);
            if (dto is null || dto.Status != ContractorTransactionStatus.Draft) return NotFound();
            await FillForm(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.ContractorManage)]
        public async Task<IActionResult> Save(ContractorTransactionDto dto, bool post = false)
        {
            int id;
            try
            {
                if (!ModelState.IsValid) throw new ConstructionDomainException("Check the amount and the date.");
                id = await _contractors.SaveTransactionAsync(dto);
            }
            catch (ConstructionDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                await FillForm(dto);
                return View("Form", dto);
            }
            var what = dto.Kind == ContractorTransactionKind.Bill ? "Bill" : "Payment";
            if (!post)
            {
                TempData["Success"] = $"{what} saved as a draft.";
                return RedirectToAction(nameof(Details), new { id });
            }
            try
            {
                await _contractors.PostTransactionAsync(id);
                TempData["Success"] = $"{what} saved and posted; its journal is waiting for approval in Accounting.";
            }
            catch (ConstructionDomainException ex) { TempData["Error"] = "Saved as a draft, but not posted: " + ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }

        private async Task FillForm(ContractorTransactionDto dto) =>
            ViewBag.Options = await _contractors.TransactionOptionsAsync(dto.Kind, dto.WorkOrderId == 0 ? null : dto.WorkOrderId);

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.ContractorPost)]
        public Task<IActionResult> Post(int id) => Act(id, () => _contractors.PostTransactionAsync(id), "Posted; the journal is waiting for approval in Accounting.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.ContractorPost)]
        public Task<IActionResult> Send(int id) => Act(id, () => _contractors.SendTransactionAsync(id), "Sent to Accounting.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.ContractorManage)]
        public Task<IActionResult> Cancel(int id, string reason) => Act(id, () => _contractors.CancelTransactionAsync(id, reason), "Cancelled.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.ContractorPost)]
        public Task<IActionResult> Reverse(int id, string reason) => Act(id, () => _contractors.ReverseTransactionAsync(id, reason), "Reversed.");

        private async Task<IActionResult> Act(int id, Func<Task> action, string success)
        {
            try { await action(); TempData["Success"] = success; }
            catch (ConstructionDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
