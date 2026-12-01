using System.Text;
using Erp.Modules.Accounting;
using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Security;
using Erp.Modules.Accounting.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Accounting.Controllers
{
    [Area("Accounting")]
    [Authorize(Policy = AccountingPermissions.AccountView)]
    public class AccountController : Controller
    {
        private readonly IAccountService _accounts;

        public AccountController(IAccountService accounts) => _accounts = accounts;

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.AccountManage)]
        public async Task<IActionResult> LoadTemplate()
        {
            try { TempData["Success"] = $"{await _accounts.ApplyTemplateAsync(ChartTemplates.Bangladesh)} accounts created from the standard template."; }
            catch (AccountingDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var rows = new List<AccountNodeDto>();
            void Flatten(IEnumerable<AccountNodeDto> nodes)
            {
                foreach (var n in nodes) { rows.Add(n); Flatten(n.Children); }
            }
            Flatten(await _accounts.GetTreeAsync());
            return View(rows);
        }

        [HttpGet, Authorize(Policy = AccountingPermissions.AccountManage)]
        public async Task<IActionResult> Create(int? parentId)
        {
            try
            {
                var dto = new AccountSaveDto { ParentId = parentId, Code = await _accounts.SuggestNextCodeAsync(parentId) };
                await LoadParentsAsync();
                return View("Form", dto);
            }
            catch (AccountingDomainException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(nameof(Index));
            }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.AccountManage)]
        public async Task<IActionResult> Create(AccountSaveDto dto)
        {
            if (ModelState.IsValid)
            {
                try
                {
                    await _accounts.CreateAsync(dto);
                    TempData["Success"] = "Account created.";
                    return RedirectToAction(nameof(Index));
                }
                catch (AccountingDomainException ex) { ModelState.AddModelError(string.Empty, ex.Message); }
            }
            await LoadParentsAsync();
            return View("Form", dto);
        }

        [HttpGet, Authorize(Policy = AccountingPermissions.AccountManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _accounts.GetForEditAsync(id);
            if (dto is null) return NotFound();
            await LoadParentsAsync(id);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.AccountManage)]
        public async Task<IActionResult> Edit(AccountSaveDto dto)
        {
            if (ModelState.IsValid)
            {
                try
                {
                    await _accounts.UpdateAsync(dto);
                    TempData["Success"] = "Account updated.";
                    return RedirectToAction(nameof(Index));
                }
                catch (AccountingDomainException ex) { ModelState.AddModelError(string.Empty, ex.Message); }
            }
            await LoadParentsAsync(dto.Id);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.AccountManage)]
        public async Task<IActionResult> Move(int id, int newParentId) =>
            await RunAsync(() => _accounts.MoveAsync(id, newParentId), "Account moved.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.AccountManage)]
        public async Task<IActionResult> Deactivate(int id) =>
            await RunAsync(() => _accounts.DeactivateAsync(id), "Account deactivated.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.AccountManage)]
        public async Task<IActionResult> Activate(int id) =>
            await RunAsync(() => _accounts.ActivateAsync(id), "Account activated.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.AccountManage)]
        public async Task<IActionResult> Delete(int id) =>
            await RunAsync(() => _accounts.DeleteAsync(id), "Account deleted.");

        [HttpGet]
        public async Task<IActionResult> Export() =>
            File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(await _accounts.ExportCsvAsync())).ToArray(),
                "text/csv", "chart-of-accounts.csv");

        [HttpGet, Authorize(Policy = AccountingPermissions.AccountManage)]
        public IActionResult Import() => View();

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AccountingPermissions.AccountManage)]
        public async Task<IActionResult> Import(IFormFile? file)
        {
            if (file is null || file.Length == 0)
            {
                ModelState.AddModelError(string.Empty, "Choose a CSV file.");
                return View();
            }
            if (file.Length > 2 * 1024 * 1024)
            {
                ModelState.AddModelError(string.Empty, "The file is too large (2 MB maximum).");
                return View();
            }
            using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8);
            var result = await _accounts.ImportCsvAsync(await reader.ReadToEndAsync());
            if (result.Succeeded)
            {
                TempData["Success"] = $"Imported {result.Created} accounts.";
                return RedirectToAction(nameof(Index));
            }
            return View(result);
        }

        private async Task<IActionResult> RunAsync(Func<Task> action, string successMessage)
        {
            try
            {
                await action();
                TempData["Success"] = successMessage;
            }
            catch (AccountingDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Index));
        }

        /// <summary>Group accounts (the only valid parents) for the parent dropdown.</summary>
        private async Task LoadParentsAsync(int? excludeId = null)
        {
            var flat = await _accounts.GetFlatAsync();
            ViewBag.Parents = flat.Where(a => a.IsGroup && a.IsActive && a.Id != excludeId).ToList();
            ViewBag.Node = excludeId is null ? null : flat.FirstOrDefault(a => a.Id == excludeId);
        }
    }
}
