using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Security;
using Erp.Modules.PurchaseInventory.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.PurchaseInventory.Controllers
{
    /// <summary>Stock entries waiting to go to Accounting, and the accounts they use.</summary>
    [Area("PurchaseInventory")]
    [Authorize(Policy = PurchaseInventoryPermissions.PostingManage)]
    public class PostingController : Controller
    {
        private readonly IAccountingPostingService _posting;

        public PostingController(IAccountingPostingService posting) => _posting = posting;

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
            catch (PiDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public async Task<IActionResult> Settings()
        {
            ViewBag.Accounts = await _posting.ListAccountsAsync();
            return View(await _posting.GetSettingsAsync());
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Settings(PostingSettingsDto dto)
        {
            try
            {
                // An unchosen account is reported by the service; a tolerance that did not parse would be saved as zero.
                if (ModelState[nameof(dto.PriceTolerancePercent)]?.Errors.Count > 0) throw new PiDomainException("Check the price tolerance.");
                await _posting.SaveSettingsAsync(dto);
                TempData["Success"] = "Posting accounts saved.";
                return RedirectToAction(nameof(Index));
            }
            catch (PiDomainException ex)
            {
                ModelState.Clear();
                ModelState.AddModelError("", ex.Message);
                ViewBag.Accounts = await _posting.ListAccountsAsync();
                return View(dto);
            }
        }
    }
}
