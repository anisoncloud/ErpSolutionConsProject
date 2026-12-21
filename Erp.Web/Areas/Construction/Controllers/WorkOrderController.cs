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
    [Authorize(Policy = ConstructionPermissions.ContractorView)]
    public class WorkOrderController : Controller
    {
        private readonly IContractorService _contractors;
        public WorkOrderController(IContractorService contractors) => _contractors = contractors;

        [HttpGet]
        public async Task<IActionResult> Index(int? projectId, int? contractorId, WorkOrderStatus? status, string? term)
        {
            ViewBag.ProjectId = projectId;
            ViewBag.ContractorId = contractorId;
            ViewBag.Status = status;
            ViewBag.Term = term;
            ViewBag.Options = await _contractors.WorkOrderOptionsAsync(projectId, contractorId);
            return View(await _contractors.ListWorkOrdersAsync(projectId, contractorId, status, term));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var wo = await _contractors.GetWorkOrderAsync(id);
            return wo is null ? NotFound() : View(wo);
        }

        [HttpGet, Authorize(Policy = ConstructionPermissions.ContractorManage)]
        public async Task<IActionResult> Create(int? projectId, int? contractorId)
        {
            var dto = new WorkOrderDto { ProjectId = projectId ?? 0, ContractorId = contractorId ?? 0 };
            ViewBag.Options = await _contractors.WorkOrderOptionsAsync();
            return View("Form", dto);
        }

        [HttpGet, Authorize(Policy = ConstructionPermissions.ContractorManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var wo = await _contractors.GetWorkOrderAsync(id);
            if (wo is null || wo.WorkOrder.Status == WorkOrderStatus.Cancelled) return NotFound();
            ViewBag.Options = await _contractors.WorkOrderOptionsAsync(wo.WorkOrder.ProjectId, wo.WorkOrder.ContractorId);
            return View("Form", wo.WorkOrder);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.ContractorManage)]
        public async Task<IActionResult> Save(WorkOrderDto dto)
        {
            try
            {
                if (!ModelState.IsValid) throw new ConstructionDomainException("Check the amount and the dates.");
                var id = await _contractors.SaveWorkOrderAsync(dto);
                TempData["Success"] = "Work order saved.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (ConstructionDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                ViewBag.Options = await _contractors.WorkOrderOptionsAsync(dto.ProjectId, dto.ContractorId);
                return View("Form", dto);
            }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.ContractorManage)]
        public async Task<IActionResult> Status(int id, WorkOrderStatus status)
        {
            try
            {
                await _contractors.SetWorkOrderStatusAsync(id, status);
                TempData["Success"] = status switch
                {
                    WorkOrderStatus.Completed => "Work marked completed. Payments can still be made against it.",
                    WorkOrderStatus.Cancelled => "Work order cancelled.",
                    _ => "Work order reopened."
                };
            }
            catch (ConstructionDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
