using Erp.Modules.Construction.DTOs;
using Erp.Modules.Construction.Entities;
using Erp.Modules.Construction.Enums;
using Erp.Modules.Construction.Security;
using Erp.Modules.Construction.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Construction.Controllers
{
    [Area("Construction")]
    [Authorize(Policy = ConstructionPermissions.SalaryView)]
    public class StaffAdvanceController : Controller
    {
        private readonly ISalaryService _salary;
        public StaffAdvanceController(ISalaryService salary) => _salary = salary;

        [HttpGet]
        public async Task<IActionResult> Index(int? projectId, SalarySheetStatus? status, string? term)
        {
            ViewBag.ProjectId = projectId;
            ViewBag.Status = status;
            ViewBag.Term = term;
            ViewBag.Options = await _salary.FormOptionsAsync(projectId);
            ViewBag.Balances = await _salary.AdvanceBalancesAsync();
            return View(await _salary.ListAdvancesAsync(projectId, status, term));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _salary.GetAdvanceAsync(id);
            return dto is null ? NotFound() : View(dto);
        }

        [HttpGet, Authorize(Policy = ConstructionPermissions.SalaryManage)]
        public async Task<IActionResult> Create(int? projectId)
        {
            var dto = new StaffAdvanceDto { ProjectId = projectId ?? 0 };
            ViewBag.Options = await _salary.FormOptionsAsync();
            var o = (SalaryFormOptions)ViewBag.Options;
            if (o.CashAccounts.Count == 1) dto.PaymentAccountCode = o.CashAccounts[0].Code;
            return View("Form", dto);
        }

        [HttpGet, Authorize(Policy = ConstructionPermissions.SalaryManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _salary.GetAdvanceAsync(id);
            if (dto is null || dto.Status != SalarySheetStatus.Draft) return NotFound();
            ViewBag.Options = await _salary.FormOptionsAsync(dto.ProjectId);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.SalaryManage)]
        public async Task<IActionResult> Save(StaffAdvanceDto dto, bool post = false)
        {
            int id;
            try
            {
                if (!ModelState.IsValid) throw new ConstructionDomainException("Check the amount and the date.");
                id = await _salary.SaveAdvanceAsync(dto);
            }
            catch (ConstructionDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                ViewBag.Options = await _salary.FormOptionsAsync(dto.ProjectId);
                return View("Form", dto);
            }
            if (!post)
            {
                TempData["Success"] = "Advance saved as a draft.";
                return RedirectToAction(nameof(Details), new { id });
            }
            try
            {
                await _salary.PostAdvanceAsync(id);
                TempData["Success"] = "Advance saved and posted; its journal is waiting for approval in Accounting.";
            }
            catch (ConstructionDomainException ex) { TempData["Error"] = "Saved as a draft, but not posted: " + ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.SalaryPost)]
        public Task<IActionResult> Post(int id) => Act(id, () => _salary.PostAdvanceAsync(id), "Posted; the journal is waiting for approval in Accounting.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.SalaryPost)]
        public Task<IActionResult> Send(int id) => Act(id, () => _salary.SendAdvanceAsync(id), "Sent to Accounting.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.SalaryManage)]
        public Task<IActionResult> Cancel(int id, string reason) => Act(id, () => _salary.CancelAdvanceAsync(id, reason), "Advance cancelled.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.SalaryPost)]
        public Task<IActionResult> Reverse(int id, string reason) => Act(id, () => _salary.ReverseAdvanceAsync(id, reason), "Advance reversed.");

        private async Task<IActionResult> Act(int id, Func<Task> action, string success)
        {
            try { await action(); TempData["Success"] = success; }
            catch (ConstructionDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
