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
    [Authorize(Policy = ConstructionPermissions.ProjectView)]
    public class ProjectController : Controller
    {
        private readonly IProjectService _projects;
        private readonly IProjectReportService _reports;
        public ProjectController(IProjectService projects, IProjectReportService reports)
        {
            _projects = projects;
            _reports = reports;
        }

        [HttpGet]
        public async Task<IActionResult> Index(string? term, ProjectStatus? status, bool inactive = false)
        {
            ViewBag.Term = term;
            ViewBag.Status = status;
            ViewBag.Inactive = inactive;
            return View(await _projects.ListAsync(term, status, inactive));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var project = await _projects.GetAsync(id);
            if (project is null) return NotFound();
            ViewBag.Cost = await _reports.ProjectCostAsync(id);
            return View(project);
        }

        [HttpGet, Authorize(Policy = ConstructionPermissions.ProjectManage)]
        public IActionResult Create() => View("Form", new ProjectFormDto { StartDate = DateTime.Today });

        [HttpGet, Authorize(Policy = ConstructionPermissions.ProjectManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var project = await _projects.GetAsync(id);
            return project is null ? NotFound() : View("Form", project);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.ProjectManage)]
        public async Task<IActionResult> Save(ProjectFormDto dto)
        {
            if (!ModelState.IsValid) return View("Form", dto);
            try
            {
                var id = await _projects.SaveAsync(dto);
                TempData["Success"] = dto.Id == 0 ? "Project created, with its site store." : "Project saved.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (ConstructionDomainException ex)
            {
                ModelState.AddModelError(string.Empty, ex.Message);
                return View("Form", dto);
            }
        }
    }
}
