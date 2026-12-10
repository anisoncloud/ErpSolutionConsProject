using Erp.Core.Security;
using Erp.Infrastructure.Identity;
using Erp.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Admin.Controllers
{
    /// <summary>Roles and the permissions each one gives.</summary>
    [Area("Admin")]
    [Authorize(Policy = AdminPermissions.RoleManage)]
    public class RolesController : Controller
    {
        private readonly IUserAdministrationService _admin;
        public RolesController(IUserAdministrationService admin) => _admin = admin;

        [HttpGet]
        public async Task<IActionResult> Index() => View(await _admin.ListRolesAsync());

        [HttpGet]
        public IActionResult Create() => View("Edit", new RoleDetails());

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(string name, string? description, List<string>? permissions)
        {
            try
            {
                var id = await _admin.CreateRoleAsync(name, description, permissions ?? new(), this.Actor());
                TempData["Success"] = "Role created.";
                return RedirectToAction(nameof(Edit), new { id });
            }
            catch (UserAdminException ex)
            {
                TempData["Error"] = ex.Message;
                return View("Edit", new RoleDetails { Name = name, Description = description, Permissions = permissions ?? new() });
            }
        }

        [HttpGet]
        public async Task<IActionResult> Edit(Guid id)
        {
            var role = await _admin.GetRoleAsync(id);
            return role is null ? NotFound() : View(role);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(Guid id, string name, string? description, List<string>? permissions)
        {
            try
            {
                await _admin.UpdateRoleAsync(id, name, description, permissions ?? new(), this.Actor());
                TempData["Success"] = "Role saved. Its users get the change within two minutes, without signing out.";
            }
            catch (UserAdminException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Edit), new { id });
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(Guid id)
        {
            try
            {
                await _admin.DeleteRoleAsync(id, this.Actor());
                TempData["Success"] = "Role deleted.";
                return RedirectToAction(nameof(Index));
            }
            catch (UserAdminException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(nameof(Edit), new { id });
            }
        }
    }
}
