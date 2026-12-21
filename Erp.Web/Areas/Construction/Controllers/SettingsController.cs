using Erp.Modules.Construction.DTOs;
using Erp.Modules.Construction.Entities;
using Erp.Modules.Construction.Security;
using Erp.Modules.Construction.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Construction.Controllers
{
    /// <summary>Construction's Accounting settings: where contractor bills go.</summary>
    [Area("Construction")]
    [Authorize(Policy = ConstructionPermissions.SetupManage)]
    public class SettingsController : Controller
    {
        private readonly IContractorService _contractors;
        public SettingsController(IContractorService contractors) => _contractors = contractors;

        [HttpGet]
        public async Task<IActionResult> Index() => View(await _contractors.GetSettingsAsync());

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Index(ConstructionSettingsDto dto)
        {
            try
            {
                await _contractors.SaveSettingsAsync(dto);
                TempData["Success"] = "Settings saved.";
                return RedirectToAction(nameof(Index));
            }
            catch (ConstructionDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                dto.Accounts = (await _contractors.GetSettingsAsync()).Accounts;
                return View(dto);
            }
        }
    }
}
