using Erp.Core.Contracts.Inventory;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.PurchaseInventory.Services
{
    public class ProjectMaterialReport : IProjectMaterialReport
    {
        private readonly IPurchaseInventoryUnitOfWork _uow;
        public ProjectMaterialReport(IPurchaseInventoryUnitOfWork uow) => _uow = uow;

        private async Task<Dictionary<int, Product>> ProductsAsync(IEnumerable<int> ids)
        {
            var list = ids.Distinct().ToList();
            return await _uow.Products.Query().AsNoTracking().Include(p => p.UnitOfMeasure).Where(p => list.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        }

        public async Task<IReadOnlyList<MaterialPurchaseLine>> PurchaseLinesAsync(ProjectMaterialFilter f)
        {
            var projects = f.ProjectIds.ToList();
            var stores = f.WarehouseIds.ToList();
            var from = f.From?.Date ?? DateTime.MinValue;
            var to = f.To?.Date ?? DateTime.MaxValue.Date;

            var direct = await _uow.DirectPurchases.Query().AsNoTracking().Include(p => p.Lines)
                .Where(p => !p.IsDeleted && p.Status == DirectPurchaseStatus.Posted && p.PurchaseDate >= from && p.PurchaseDate <= to
                            && ((p.ProjectId != null && projects.Contains(p.ProjectId.Value)) || stores.Contains(p.WarehouseId)))
                .ToListAsync();
            var receipts = await _uow.GoodsReceipts.Query().AsNoTracking().Include(r => r.Lines)
                .Where(r => !r.IsDeleted && r.Status == GoodsReceiptStatus.Posted && r.ReceiptDate >= from && r.ReceiptDate <= to && stores.Contains(r.WarehouseId))
                .ToListAsync();

            var supplierIds = direct.Where(p => p.SupplierId != null).Select(p => p.SupplierId!.Value).Concat(receipts.Select(r => r.SupplierId)).Distinct().ToList();
            var suppliers = await _uow.Suppliers.Query().AsNoTracking().Where(s => supplierIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name);
            var products = await ProductsAsync(direct.SelectMany(p => p.Lines.Select(l => l.ProductId)).Concat(receipts.SelectMany(r => r.Lines.Select(l => l.ProductId))));

            MaterialPurchaseLine Line(DateTime date, string source, int id, string number, int? projectId, int warehouseId, string seller, bool hasSupplier,
                int productId, decimal quantity, decimal rate, decimal amount, decimal? trucks, string? vehicle, string? challan)
            {
                var p = products.GetValueOrDefault(productId);
                return new MaterialPurchaseLine(date, source, id, number, projectId, warehouseId, seller, hasSupplier, productId, p?.Code ?? "?", p?.Name ?? "?",
                    p?.UnitOfMeasure?.Code, p?.IsStocked ?? true, quantity, rate, amount, trucks, vehicle, challan);
            }

            var lines = new List<MaterialPurchaseLine>();
            foreach (var p in direct)
            {
                var seller = p.SupplierId is int s ? suppliers.GetValueOrDefault(s) ?? $"Supplier #{s}" : p.VendorName ?? "Cash purchase";
                lines.AddRange(p.Lines.OrderBy(l => l.LineNo).Select(l => Line(p.PurchaseDate, "Direct purchase", p.Id, p.Number, p.ProjectId, p.WarehouseId,
                    seller, p.SupplierId != null, l.ProductId, l.Quantity, l.UnitPrice, l.Amount, l.TruckCount, l.VehicleNo, l.ChallanNo)));
            }
            foreach (var r in receipts)
            {
                var seller = suppliers.GetValueOrDefault(r.SupplierId) ?? $"Supplier #{r.SupplierId}";
                lines.AddRange(r.Lines.Where(l => l.AcceptedQuantity > 0).OrderBy(l => l.Id).Select(l => Line(r.ReceiptDate, "Goods receipt", r.Id, r.Number, null,
                    r.WarehouseId, seller, true, l.ProductId, l.AcceptedQuantity, l.UnitCost, Math.Round(l.AcceptedQuantity * l.UnitCost, 2, MidpointRounding.AwayFromZero),
                    null, null, r.DeliveryNote)));
            }
            return lines.OrderBy(l => l.Date).ThenBy(l => l.Number).ToList();
        }

        public async Task<IReadOnlyList<MaterialIssueLine>> IssueLinesAsync(ProjectMaterialFilter f)
        {
            var projects = f.ProjectIds.ToList();
            var from = f.From?.Date ?? DateTime.MinValue;
            var to = f.To?.Date ?? DateTime.MaxValue.Date;
            var issues = await _uow.StockIssues.Query().AsNoTracking().Include(i => i.Lines)
                .Where(i => !i.IsDeleted && i.Status == StockIssueStatus.Posted && i.ProjectId != null && projects.Contains(i.ProjectId.Value)
                            && i.IssueDate >= from && i.IssueDate <= to)
                .ToListAsync();
            var products = await ProductsAsync(issues.SelectMany(i => i.Lines.Select(l => l.ProductId)));
            return issues.SelectMany(i => i.Lines.OrderBy(l => l.Id).Select(l =>
            {
                var p = products.GetValueOrDefault(l.ProductId);
                return new MaterialIssueLine(i.IssueDate, i.Id, i.Number, i.ProjectId, i.WorkArea, i.IssuedTo, l.ProductId, p?.Code ?? "?", p?.Name ?? "?",
                    p?.UnitOfMeasure?.Code, l.Quantity, l.Value);
            })).OrderBy(l => l.Date).ThenBy(l => l.Number).ToList();
        }

        public async Task<IReadOnlyList<MaterialBalanceRow>> BalanceAsync(int warehouseId, DateTime from, DateTime to)
        {
            var start = from.Date;
            var end = to.Date;
            var rows = await _uow.StockMovements.Query().AsNoTracking().Where(m => m.WarehouseId == warehouseId && m.Date <= end)
                .GroupBy(m => new { m.ProductId, m.Type, Before = m.Date < start })
                .Select(g => new { g.Key.ProductId, g.Key.Type, g.Key.Before, Quantity = g.Sum(m => m.Quantity), Value = g.Sum(m => m.Value) })
                .ToListAsync();
            var products = await ProductsAsync(rows.Select(r => r.ProductId));
            var received = new[] { StockMovementType.Receipt, StockMovementType.ReceiptReversal, StockMovementType.DirectPurchase, StockMovementType.DirectPurchaseReversal };
            var issued = new[] { StockMovementType.Issue, StockMovementType.IssueReversal };
            return rows.GroupBy(r => r.ProductId).Select(g =>
            {
                var p = products.GetValueOrDefault(g.Key);
                var opening = g.Where(r => r.Before).Sum(r => r.Quantity);
                var inPeriod = g.Where(r => !r.Before).ToList();
                var rec = inPeriod.Where(r => received.Contains(r.Type)).Sum(r => r.Quantity);
                var iss = -inPeriod.Where(r => issued.Contains(r.Type)).Sum(r => r.Quantity);
                var other = inPeriod.Where(r => !received.Contains(r.Type) && !issued.Contains(r.Type)).Sum(r => r.Quantity);
                return new MaterialBalanceRow(g.Key, p?.Code ?? "?", p?.Name ?? "?", p?.UnitOfMeasure?.Code, opening, rec, iss, other,
                    opening + rec - iss + other, g.Sum(r => r.Value));
            })
            .Where(r => r.Opening != 0 || r.Received != 0 || r.Issued != 0 || r.Other != 0 || r.ClosingValue != 0)
            .OrderBy(r => r.ProductCode).ToList();
        }
    }
}
