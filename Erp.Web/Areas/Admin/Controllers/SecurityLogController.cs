using Erp.Core.Security;
using Erp.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Admin.Controllers
{
    /// <summary>Sign-ins, password changes and every change to users and roles.</summary>
    [Area("Admin")]
    [Authorize(Policy = AdminPermissions.AuditView)]
    public class SecurityLogController : Controller
    {
        private readonly ISecurityLog _log;
        public SecurityLogController(ISecurityLog log) => _log = log;

        [HttpGet]
        public async Task<IActionResult> Index(string? term, string? type, DateTime? from, DateTime? to, int pageNumber = 1)
        {
            ViewBag.Term = term;
            ViewBag.Type = type;
            ViewBag.From = from;
            ViewBag.To = to;
            return View(await _log.SearchAsync(term, type, from, to, pageNumber));
        }
    }
}
