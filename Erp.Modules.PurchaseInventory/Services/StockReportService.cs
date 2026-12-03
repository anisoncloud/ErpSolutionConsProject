using System.Globalization;
using System.Text;
using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.PurchaseInventory.Services
{
    public class StockSummaryRowDto
    {
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string? UnitCode { get; set; }
        public string WarehouseName { get; set; } = string.Empty;
        public decimal OpeningQuantity { get; set; }
        public decimal OpeningValue { get; set; }
        public decimal InQuantity { get; set; }
        public decimal InValue { get; set; }
        public decimal OutQuantity { get; set; }
        public decimal OutValue { get; set; }
        public decimal ClosingQuantity => OpeningQuantity + InQuantity - OutQuantity;
        public decimal ClosingValue => OpeningValue + InValue - OutValue;
    }

    public class ReorderRowDto
    {
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string? UnitCode { get; set; }
        public decimal ReorderLevel { get; set; }
        public decimal OnHand { get; set; }
        public decimal OnOrder { get; set; }
        /// <summary>What is still missing to get back to the reorder level, counting open orders.</summary>
        public decimal Shortfall => Math.Max(0, ReorderLevel - OnHand - OnOrder);
    }

    public interface IStockReportService
    {
        /// <summary>Opening, in, out and closing per product and warehouse for a period, from the movement ledger.</summary>
        Task<List<StockSummaryRowDto>> SummaryAsync(DateTime from, DateTime to, int? warehouseId);
        /// <summary>Quantity and value held at the end of a date.</summary>
        Task<List<StockSummaryRowDto>> ValuationAsync(DateTime asOf, int? warehouseId);
        /// <summary>Active stocked products at or below their reorder level (all warehouses together).</summary>
        Task<List<ReorderRowDto>> ReorderAsync();
    }

    public class StockReportService : IStockReportService
    {
        private readonly IPurchaseInventoryUnitOfWork _uow;
        public StockReportService(IPurchaseInventoryUnitOfWork uow) => _uow = uow;

        public async Task<List<StockSummaryRowDto>> SummaryAsync(DateTime from, DateTime to, int? warehouseId)
        {
            var start = from.Date;
            var end = to.Date;
            var movements = _uow.StockMovements.Query().AsNoTracking().Where(m => m.Date <= end);
            if (warehouseId is int w) movements = movements.Where(m => m.WarehouseId == w);

            var sums = await movements.GroupBy(m => new { m.ProductId, m.WarehouseId }).Select(g => new
            {
                g.Key.ProductId,
                g.Key.WarehouseId,
                OpeningQuantity = g.Sum(m => m.Date < start ? m.Quantity : 0),
                OpeningValue = g.Sum(m => m.Date < start ? m.Value : 0),
                InQuantity = g.Sum(m => m.Date >= start && m.Quantity > 0 ? m.Quantity : 0),
                InValue = g.Sum(m => m.Date >= start && m.Quantity > 0 ? m.Value : 0),
                OutQuantity = g.Sum(m => m.Date >= start && m.Quantity < 0 ? -m.Quantity : 0),
                OutValue = g.Sum(m => m.Date >= start && m.Quantity < 0 ? -m.Value : 0)
            }).ToListAsync();

            var ids = sums.Select(s => s.ProductId).Distinct().ToList();
            var products = await _uow.Products.Query().AsNoTracking().Include(p => p.UnitOfMeasure).Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
            var warehouses = await _uow.Warehouses.Query().AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name);

            return sums.Select(s => new StockSummaryRowDto
            {
                ProductId = s.ProductId,
                ProductCode = products.GetValueOrDefault(s.ProductId)?.Code ?? "?",
                ProductName = products.GetValueOrDefault(s.ProductId)?.Name ?? "?",
                UnitCode = products.GetValueOrDefault(s.ProductId)?.UnitOfMeasure?.Code,
                WarehouseName = warehouses.GetValueOrDefault(s.WarehouseId) ?? "?",
                OpeningQuantity = s.OpeningQuantity, OpeningValue = s.OpeningValue,
                InQuantity = s.InQuantity, InValue = s.InValue, OutQuantity = s.OutQuantity, OutValue = s.OutValue
            })
            // Nothing held and nothing happened: leave it out.
            .Where(r => r.OpeningQuantity != 0 || r.InQuantity != 0 || r.OutQuantity != 0 || r.OpeningValue != 0)
            .OrderBy(r => r.ProductCode).ThenBy(r => r.WarehouseName).ToList();
        }

        public async Task<List<StockSummaryRowDto>> ValuationAsync(DateTime asOf, int? warehouseId)
        {
            // Everything up to the date counts as "opening" of the day after it.
            var rows = await SummaryAsync(asOf.Date.AddDays(1), asOf.Date, warehouseId);
            return rows.Where(r => r.ClosingQuantity != 0 || r.ClosingValue != 0).ToList();
        }

        public async Task<List<ReorderRowDto>> ReorderAsync()
        {
            var products = await _uow.Products.Query().AsNoTracking().Include(p => p.UnitOfMeasure)
                .Where(p => !p.IsDeleted && p.IsActive && p.IsStocked && p.ReorderLevel > 0).ToListAsync();
            var ids = products.Select(p => p.Id).ToList();
            var onHand = await _uow.StockBalances.Query().AsNoTracking().Where(b => ids.Contains(b.ProductId))
                .GroupBy(b => b.ProductId).Select(g => new { g.Key, Quantity = g.Sum(b => b.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Quantity);
            var onOrder = await _uow.PurchaseOrders.Query().AsNoTracking()
                .Where(o => !o.IsDeleted && (o.Status == PurchaseOrderStatus.Approved || o.Status == PurchaseOrderStatus.Sent || o.Status == PurchaseOrderStatus.PartiallyReceived))
                .SelectMany(o => o.Lines).Where(l => ids.Contains(l.ProductId))
                .GroupBy(l => l.ProductId).Select(g => new { g.Key, Quantity = g.Sum(l => l.Quantity - l.ReceivedQuantity) }).ToDictionaryAsync(x => x.Key, x => x.Quantity);

            return products.Select(p => new ReorderRowDto
            {
                ProductId = p.Id, ProductCode = p.Code, ProductName = p.Name, UnitCode = p.UnitOfMeasure?.Code, ReorderLevel = p.ReorderLevel,
                OnHand = onHand.GetValueOrDefault(p.Id), OnOrder = onOrder.GetValueOrDefault(p.Id)
            })
            .Where(r => r.OnHand <= r.ReorderLevel)
            .OrderByDescending(r => r.Shortfall > 0).ThenBy(r => r.ProductCode).ToList();
        }
    }

    /// <summary>CSV for the stock reports. Text that a spreadsheet would run as a formula is defused.</summary>
    public static class StockCsv
    {
        public static string Write(IEnumerable<string> header, IEnumerable<IEnumerable<object?>> rows)
        {
            var sb = new StringBuilder();
            sb.AppendLine(string.Join(",", header.Select(h => Cell(h))));
            foreach (var row in rows) sb.AppendLine(string.Join(",", row.Select(Cell)));
            return sb.ToString();
        }

        private static string Cell(object? value)
        {
            if (value is decimal d) return d.ToString(CultureInfo.InvariantCulture);
            var text = value?.ToString() ?? "";
            if (text.Length > 0 && "=+-@\t\r".Contains(text[0])) text = "'" + text;
            return text.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
        }
    }
}
