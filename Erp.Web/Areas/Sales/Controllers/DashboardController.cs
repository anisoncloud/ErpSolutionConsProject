using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Sales.Controllers
{
    [Area("Sales")]
    [Authorize]
    public class DashboardController : Controller
    {
        public IActionResult Index() => View();
    }
}
