using Erp.Modules.Construction.DTOs;
using Erp.Modules.Construction.Entities;
using Erp.Modules.Construction.Enums;
using Erp.Modules.Construction.Security;
using Erp.Modules.Construction.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Erp.Web.Models;

namespace Erp.Web.Areas.Construction.Controllers
{
    [Area("Construction")]
    [Authorize(Policy = ConstructionPermissions.SalaryView)]
    public class SalarySheetController : Controller
    {
        private const int BlankRows = 3;
        private readonly ISalaryService _salary;
        public SalarySheetController(ISalaryService salary) => _salary = salary;

        [HttpGet]
        public async Task<IActionResult> Index(int? projectId, int? year, SalarySheetStatus? status)
        {
            ViewBag.ProjectId = projectId;
            ViewBag.Year = year;
            ViewBag.Status = status;
            ViewBag.Options = await _salary.FormOptionsAsync(projectId);
            return View(await _salary.ListSheetsAsync(projectId, year, status));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _salary.GetSheetAsync(id);
            return dto is null ? NotFound() : View(dto);
        }

        /// <summary>Step 1 chooses the project and month; step 2 is the sheet, copied from the previous month.</summary>
        [HttpGet, Authorize(Policy = ConstructionPermissions.SalaryManage)]
        public async Task<IActionResult> Create(int? projectId, int? year, int? month)
        {
            if (projectId is not int p || year is not int y || month is not int m)
            {
                ViewBag.Options = await _salary.FormOptionsAsync();
                ViewBag.ProjectId = projectId;
                return View("Start");
            }
            var dto = await _salary.NewSheetAsync(p, y, m);
            await FillForm(dto);
            var o = (SalaryFormOptions)ViewBag.Options;
            if (string.IsNullOrEmpty(dto.PaymentAccountCode) && o.CashAccounts.Count == 1) dto.PaymentAccountCode = o.CashAccounts[0].Code;
            return View("Form", dto);
        }

        [HttpGet, Authorize(Policy = ConstructionPermissions.SalaryManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _salary.GetSheetForEditAsync(id);
            if (dto is null) return NotFound();
            await FillForm(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.SalaryManage)]
        public async Task<IActionResult> Save(SalarySheetEditDto dto, bool post = false)
        {
            ModelState.IgnoreEmptyLineBoxes();
            int id;
            try
            {
                if (!ModelState.IsValid) throw new ConstructionDomainException("Check the amounts and the date.");
                id = await _salary.SaveSheetAsync(dto);
            }
            catch (ConstructionDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                await FillForm(dto);
                return View("Form", dto);
            }
            if (!post)
            {
                TempData["Success"] = "Salary sheet saved as a draft.";
                return RedirectToAction(nameof(Details), new { id });
            }
            try
            {
                await _salary.PostSheetAsync(id);
                TempData["Success"] = "Salary sheet saved and posted; its journal is waiting for approval in Accounting.";
            }
            catch (ConstructionDomainException ex) { TempData["Error"] = "Saved as a draft, but not posted: " + ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }

        private async Task FillForm(SalarySheetEditDto dto)
        {
            ViewBag.Options = await _salary.FormOptionsAsync(dto.ProjectId);
            var balances = (await _salary.AdvanceBalancesAsync()).Where(b => b.Outstanding > 0).ToList();
            ViewBag.Balances = balances;
            dto.Lines = (dto.Lines ?? new()).Where(l => l.EmployeeId is > 0 || !string.IsNullOrWhiteSpace(l.Name) || l.Gross != 0).ToList();
            for (var i = 0; i < BlankRows; i++) dto.Lines.Add(new SalaryLineDto());
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.SalaryPost)]
        public Task<IActionResult> Post(int id) => Act(id, () => _salary.PostSheetAsync(id), "Posted; the journal is waiting for approval in Accounting.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.SalaryPost)]
        public Task<IActionResult> Send(int id) => Act(id, () => _salary.SendSheetAsync(id), "Sent to Accounting.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.SalaryManage)]
        public Task<IActionResult> Cancel(int id, string reason) => Act(id, () => _salary.CancelSheetAsync(id, reason), "Salary sheet cancelled.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.SalaryPost)]
        public Task<IActionResult> Reverse(int id, string reason) => Act(id, () => _salary.ReverseSheetAsync(id, reason), "Salary sheet reversed.");

        private async Task<IActionResult> Act(int id, Func<Task> action, string success)
        {
            try { await action(); TempData["Success"] = success; }
            catch (ConstructionDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
