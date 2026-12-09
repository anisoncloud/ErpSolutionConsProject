using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Security;
using Erp.Modules.Sales.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Sales.Controllers
{
    /// <summary>Sales entries waiting to go to Accounting as draft vouchers.</summary>
    [Area("Sales")]
    [Authorize(Policy = SalesPermissions.PostingManage)]
    public class PostingController : Controller
    {
        private readonly ISalesPostingService _posting;

        public PostingController(ISalesPostingService posting) => _posting = posting;

        [HttpGet]
        public async Task<IActionResult> Index(bool all = false)
        {
            ViewBag.All = all;
            ViewBag.Available = _posting.Available;
            return View(await _posting.ListAsync(onlyNotSent: !all));
        }

        [HttpPost, ValidateAntiForgeryToken]
        public Task<IActionResult> Send(string key) => Act(async () =>
        {
            await _posting.SendAsync(key);
            return "Sent as a draft voucher.";
        });

        [HttpPost, ValidateAntiForgeryToken]
        public Task<IActionResult> SendAll() => Act(async () => $"{await _posting.SendAllAsync()} entries sent as draft vouchers.");

        private async Task<IActionResult> Act(Func<Task<string>> action)
        {
            try { TempData["Success"] = await action(); }
            catch (SalesDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Index));
        }
    }
}
