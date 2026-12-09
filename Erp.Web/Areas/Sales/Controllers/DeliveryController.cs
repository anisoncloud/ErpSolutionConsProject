using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Security;
using Erp.Modules.Sales.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Sales.Controllers
{
    /// <summary>Deliveries: goods leaving for customers against approved orders.</summary>
    [Area("Sales")]
    [Authorize(Policy = SalesPermissions.OrderView)]
    public class DeliveryController : Controller
    {
        private readonly IDeliveryService _deliveries;

        public DeliveryController(IDeliveryService deliveries) => _deliveries = deliveries;

        [HttpGet]
        public async Task<IActionResult> Index(string? term, DeliveryStatus? status)
        {
            ViewBag.Term = term;
            ViewBag.Status = status;
            return View(await _deliveries.ListAsync(term, status));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _deliveries.GetAsync(id);
            return dto is null ? NotFound() : View(dto);
        }

        [HttpGet, Authorize(Policy = SalesPermissions.DeliveryPost)]
        public async Task<IActionResult> Create(int orderId)
        {
            try
            {
                var dto = await _deliveries.NewForOrderAsync(orderId);
                ViewBag.Warehouses = await _deliveries.ListWarehousesAsync();
                return View("Form", dto);
            }
            catch (SalesDomainException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction("Details", "Order", new { id = orderId });
            }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.DeliveryPost)]
        public Task<IActionResult> Create(DeliveryEditDto dto) => Save(dto);

        [HttpGet, Authorize(Policy = SalesPermissions.DeliveryPost)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _deliveries.GetForEditAsync(id);
            if (dto is null) return NotFound();
            ViewBag.Warehouses = await _deliveries.ListWarehousesAsync();
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.DeliveryPost)]
        public Task<IActionResult> Edit(int id, DeliveryEditDto dto) { dto.Id = id; return Save(dto); }

        private async Task<IActionResult> Save(DeliveryEditDto dto)
        {
            try
            {
                var id = await _deliveries.SaveAsync(dto);
                TempData["Success"] = "Delivery saved as a draft. Post it when the goods leave.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (SalesDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                await _deliveries.FillAsync(dto);
                ViewBag.Warehouses = await _deliveries.ListWarehousesAsync();
                return View("Form", dto);
            }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.DeliveryPost)]
        public Task<IActionResult> Post(int id) => Act(id, () => _deliveries.PostAsync(id), "Delivery posted: the goods left stock.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.DeliveryPost)]
        public Task<IActionResult> Cancel(int id, string reason) => Act(id, () => _deliveries.CancelAsync(id, reason), "Delivery cancelled.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SalesPermissions.DeliveryPost)]
        public Task<IActionResult> Reverse(int id, string reason) => Act(id, () => _deliveries.ReverseAsync(id, reason), "Delivery reversed: the goods are back in stock.");

        private async Task<IActionResult> Act(int id, Func<Task> action, string success)
        {
            try { await action(); TempData["Success"] = success; }
            catch (SalesDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
