using System.Text;
using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Security;
using Erp.Modules.Accounting.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Accounting.Controllers
{
    [Area("Accounting")]
    [Authorize(Policy = AccountingPermissions.AuditView)]
    public class AuditController : Controller
    {
        private readonly IAuditQueryService _audit;

        public AuditController(IAuditQueryService audit) => _audit = audit;

        [HttpGet]
        public async Task<IActionResult> Index(AuditSearchDto criteria) => View(await _audit.SearchAsync(criteria));

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var row = await _audit.GetAsync(id);
            return row is null ? NotFound() : View(row);
        }

        [HttpGet]
        public async Task<IActionResult> Export(AuditSearchDto criteria)
        {
            var csv = await _audit.ExportCsvAsync(criteria);
            return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv", $"audit-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv");
        }
    }
}
