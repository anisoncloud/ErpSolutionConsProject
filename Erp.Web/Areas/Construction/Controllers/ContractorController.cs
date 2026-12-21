using Erp.Modules.Construction.DTOs;
using Erp.Modules.Construction.Entities;
using Erp.Modules.Construction.Security;
using Erp.Modules.Construction.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Construction.Controllers
{
    [Area("Construction")]
    [Authorize(Policy = ConstructionPermissions.ContractorView)]
    public class ContractorController : Controller
    {
        private readonly IContractorService _contractors;
        public ContractorController(IContractorService contractors) => _contractors = contractors;

        [HttpGet]
        public async Task<IActionResult> Index(string? term, bool inactive = false)
        {
            ViewBag.Term = term;
            ViewBag.Inactive = inactive;
            return View(await _contractors.ListContractorsAsync(term, inactive));
        }

        /// <summary>The contractor's statement: work orders and the ledger of posted bills and payments.</summary>
        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var statement = await _contractors.GetStatementAsync(id);
            return statement is null ? NotFound() : View(statement);
        }

        [HttpGet, Authorize(Policy = ConstructionPermissions.ContractorManage)]
        public IActionResult Create() => View("Form", new ContractorDto());

        [HttpGet, Authorize(Policy = ConstructionPermissions.ContractorManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var c = await _contractors.GetContractorAsync(id);
            return c is null ? NotFound() : View("Form", c);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.ContractorManage)]
        public async Task<IActionResult> Save(ContractorDto dto)
        {
            try
            {
                var id = await _contractors.SaveContractorAsync(dto);
                TempData["Success"] = "Contractor saved.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (ConstructionDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                return View("Form", dto);
            }
        }
    }
}
