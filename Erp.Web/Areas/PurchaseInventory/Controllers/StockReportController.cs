using System.Text;
using Erp.Modules.PurchaseInventory.Security;
using Erp.Modules.PurchaseInventory.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.PurchaseInventory.Controllers
{
    [Area("PurchaseInventory")]
    [Authorize(Policy = PurchaseInventoryPermissions.StockView)]
    public class StockReportController : Controller
    {
        private readonly IStockReportService _reports;
        private readonly IInventoryService _inventory;

        public StockReportController(IStockReportService reports, IInventoryService inventory)
        {
            _reports = reports;
            _inventory = inventory;
        }

        [HttpGet]
        public async Task<IActionResult> Valuation(DateTime? asOf, int? warehouseId, bool csv = false)
        {
            var date = asOf?.Date ?? DateTime.Today;
            var rows = await _reports.ValuationAsync(date, warehouseId);
            if (csv)
                return Csv($"stock-valuation-{date:yyyyMMdd}.csv", new[] { "Product code", "Product", "Warehouse", "Unit", "Quantity", "Value" },
                    rows.Select(r => new object?[] { r.ProductCode, r.ProductName, r.WarehouseName, r.UnitCode, r.ClosingQuantity, r.ClosingValue }));
            await FillFilters(warehouseId);
            ViewBag.AsOf = date;
            return View(rows);
        }

        [HttpGet]
        public async Task<IActionResult> Summary(DateTime? from, DateTime? to, int? warehouseId, bool csv = false)
        {
            var end = to?.Date ?? DateTime.Today;
            var start = from?.Date ?? new DateTime(end.Year, end.Month, 1);
            if (start > end) (start, end) = (end, start);
            var rows = await _reports.SummaryAsync(start, end, warehouseId);
            if (csv)
                return Csv($"stock-movement-{start:yyyyMMdd}-{end:yyyyMMdd}.csv",
                    new[] { "Product code", "Product", "Warehouse", "Unit", "Opening qty", "Opening value", "In qty", "In value", "Out qty", "Out value", "Closing qty", "Closing value" },
                    rows.Select(r => new object?[] { r.ProductCode, r.ProductName, r.WarehouseName, r.UnitCode, r.OpeningQuantity, r.OpeningValue, r.InQuantity, r.InValue, r.OutQuantity, r.OutValue, r.ClosingQuantity, r.ClosingValue }));
            await FillFilters(warehouseId);
            ViewBag.From = start;
            ViewBag.To = end;
            return View(rows);
        }

        [HttpGet]
        public async Task<IActionResult> Reorder(bool csv = false)
        {
            var rows = await _reports.ReorderAsync();
            if (csv)
                return Csv("reorder-list.csv", new[] { "Product code", "Product", "Unit", "Reorder level", "On hand", "On order", "Shortfall" },
                    rows.Select(r => new object?[] { r.ProductCode, r.ProductName, r.UnitCode, r.ReorderLevel, r.OnHand, r.OnOrder, r.Shortfall }));
            return View(rows);
        }

        private async Task FillFilters(int? warehouseId)
        {
            ViewBag.Warehouses = await _inventory.ListWarehousesAsync();
            ViewBag.WarehouseId = warehouseId;
        }

        private FileContentResult Csv(string name, string[] header, IEnumerable<object?[]> rows)
        {
            // The byte order mark lets Excel read non-English names correctly.
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(StockCsv.Write(header, rows))).ToArray();
            return File(bytes, "text/csv", name);
        }
    }
}
