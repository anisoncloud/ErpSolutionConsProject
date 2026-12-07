using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Security;
using Erp.Modules.Sales.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Sales.Controllers
{
    /// <summary>POS terminals: warehouse, receipt prefix and the device each is used from (linked from the till page).</summary>
    [Area("Sales")]
    [Authorize(Policy = SalesPermissions.PosTerminalManage)]
    public class PosTerminalController : Controller
    {
        private readonly IPosAdminService _pos;

        public PosTerminalController(IPosAdminService pos) => _pos = pos;

        [HttpGet]
        public async Task<IActionResult> Index() => View(await _pos.ListTerminalsAsync());

        private async Task<IActionResult> FormView(PosTerminalEditDto dto)
        {
            ViewBag.Warehouses = await _pos.ListWarehousesAsync();
            return View("Form", dto);
        }

        [HttpGet]
        public Task<IActionResult> Create() => FormView(new PosTerminalEditDto());

        [HttpPost, ValidateAntiForgeryToken]
        public Task<IActionResult> Create(PosTerminalEditDto dto) => Save(dto);

        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _pos.GetTerminalAsync(id);
            return dto is null ? NotFound() : await FormView(dto);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public Task<IActionResult> Edit(int id, PosTerminalEditDto dto) { dto.Id = id; return Save(dto); }

        private async Task<IActionResult> Save(PosTerminalEditDto dto)
        {
            try
            {
                await _pos.SaveTerminalAsync(dto);
                TempData["Success"] = "Terminal saved. Link a device to it from the till page on that device.";
                return RedirectToAction(nameof(Index));
            }
            catch (SalesDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                return await FormView(dto);
            }
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Unlink(int id)
        {
            try { await _pos.UnlinkDeviceAsync(id); TempData["Success"] = "The device was unlinked. It can no longer sell on this terminal."; }
            catch (SalesDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Index));
        }
    }

    /// <summary>POS sessions (shifts) and their cash counts.</summary>
    [Area("Sales")]
    [Authorize(Policy = SalesPermissions.OrderView)]
    public class PosSessionController : Controller
    {
        private readonly IPosAdminService _pos;

        public PosSessionController(IPosAdminService pos) => _pos = pos;

        [HttpGet]
        public async Task<IActionResult> Index(int? terminalId, PosSessionStatus? status)
        {
            ViewBag.Status = status;
            return View(await _pos.ListSessionsAsync(terminalId, status));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _pos.GetSessionAsync(id);
            if (dto is null) return NotFound();
            ViewBag.Sales = await _pos.ListSalesAsync(null, id, false);
            return View(dto);
        }
    }

    /// <summary>POS sales as recorded, with those flagged for review.</summary>
    [Area("Sales")]
    [Authorize(Policy = SalesPermissions.OrderView)]
    public class PosSaleController : Controller
    {
        private readonly IPosAdminService _pos;

        public PosSaleController(IPosAdminService pos) => _pos = pos;

        [HttpGet]
        public async Task<IActionResult> Index(string? term, bool review = false)
        {
            ViewBag.Term = term;
            ViewBag.Review = review;
            return View(await _pos.ListSalesAsync(term, null, review));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _pos.GetSaleAsync(id);
            return dto is null ? NotFound() : View(dto);
        }
    }

    /// <summary>The till page (full screen). Everything on it goes through the POS API (<c>/api/pos/v1</c>) via <c>posApi</c>.</summary>
    [Area("Sales")]
    [Authorize(Policy = SalesPermissions.PosSell)]
    public class PosController : Controller
    {
        private readonly IPosAdminService _pos;
        private readonly ISalesSettingsService _settings;

        public PosController(IPosAdminService pos, ISalesSettingsService settings)
        {
            _pos = pos;
            _settings = settings;
        }

        [HttpGet]
        public IActionResult Index() => View();

        /// <summary>X report (session open) or Z report (closed), 80 mm, for printing.</summary>
        [HttpGet]
        public async Task<IActionResult> Report(int id)
        {
            var report = await _pos.ReportAsync(id);
            if (report is null) return NotFound();
            ViewBag.Header = (await _settings.GetAsync()).ReceiptHeader;
            return View(report);
        }

        /// <summary>A copy of a sale's receipt, 80 mm, for printing again.</summary>
        [HttpGet]
        public async Task<IActionResult> Receipt(int id)
        {
            var sale = await _pos.GetSaleAsync(id);
            if (sale is null) return NotFound();
            var settings = await _settings.GetAsync();
            ViewBag.Header = settings.ReceiptHeader;
            ViewBag.Footer = settings.ReceiptFooter;
            return View(sale);
        }
    }
}
