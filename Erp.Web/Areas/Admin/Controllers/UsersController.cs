using Erp.Core.Security;
using Erp.Infrastructure.Identity;
using Erp.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Admin.Controllers
{
    /// <summary>Logins: created from an employee, given roles, disabled, unlocked, given a temporary password.</summary>
    [Area("Admin")]
    [Authorize(Policy = AdminPermissions.UserView)]
    public class UsersController : Controller
    {
        private readonly IUserAdministrationService _admin;
        public UsersController(IUserAdministrationService admin) => _admin = admin;

        [HttpGet]
        public async Task<IActionResult> Index(string? term, string? status)
        {
            ViewBag.Term = term;
            ViewBag.Status = status;
            return View(await _admin.ListUsersAsync(term, status));
        }

        [HttpGet]
        public async Task<IActionResult> Details(Guid id)
        {
            var user = await _admin.GetUserAsync(id);
            if (user is null) return NotFound();
            ViewBag.Roles = await _admin.ListRolesAsync();
            return View(user);
        }

        [HttpGet, Authorize(Policy = AdminPermissions.UserManage)]
        public async Task<IActionResult> Create(string? term, int? employeeId)
        {
            ViewBag.Term = term;
            ViewBag.EmployeeId = employeeId;
            ViewBag.Employees = await _admin.EmployeesWithoutLoginAsync(term);
            ViewBag.Roles = await _admin.ListRolesAsync();
            return View();
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AdminPermissions.UserManage)]
        public async Task<IActionResult> Create(int employeeId, string email, string? password, List<string>? roles)
        {
            try
            {
                var result = await _admin.CreateFromEmployeeAsync(employeeId, email, password, roles ?? new(), this.Actor());
                // Shown once, on this page only: the password is never stored or put in a cookie.
                return View("PasswordIssued", new PasswordIssuedModel(result.UserId, email, result.Password, "The login was created."));
            }
            catch (UserAdminException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(nameof(Create), new { employeeId });
            }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AdminPermissions.UserManage)]
        public async Task<IActionResult> Roles(Guid id, List<string>? roles)
        {
            try
            {
                var conflicts = await _admin.SetRolesAsync(id, roles ?? new(), this.Actor());
                TempData["Success"] = "Roles saved. The user gets the change within two minutes, without signing out.";
                if (conflicts.Count > 0) TempData["Warning"] = $"This user now holds {conflicts.Count} risky combination(s) of duties; see the list below.";
            }
            catch (UserAdminException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AdminPermissions.UserManage)]
        public async Task<IActionResult> SetActive(Guid id, bool active)
        {
            try
            {
                await _admin.SetActiveAsync(id, active, this.Actor());
                TempData["Success"] = active ? "The login is enabled." : "The login is disabled. Open sessions end within two minutes.";
            }
            catch (UserAdminException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AdminPermissions.UserManage)]
        public async Task<IActionResult> Unlock(Guid id)
        {
            try { await _admin.UnlockAsync(id, this.Actor()); TempData["Success"] = "The login is unlocked."; }
            catch (UserAdminException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AdminPermissions.UserManage)]
        public async Task<IActionResult> ResetPassword(Guid id, string? password)
        {
            try
            {
                var user = await _admin.GetUserAsync(id);
                var result = await _admin.ResetPasswordAsync(id, password, this.Actor());
                return View("PasswordIssued", new PasswordIssuedModel(id, user?.Email ?? "", result.Password, "A temporary password was set."));
            }
            catch (UserAdminException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(nameof(Details), new { id });
            }
        }
    }

    public record PasswordIssuedModel(Guid UserId, string Email, string Password, string Message);
}
