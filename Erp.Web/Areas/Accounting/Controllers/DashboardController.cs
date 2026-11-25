using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Accounting.Controllers
{
    [Area("Accounting")]
    [Authorize]
    public class DashboardController : Controller
    {
        public IActionResult Index() => View();
    }
}
