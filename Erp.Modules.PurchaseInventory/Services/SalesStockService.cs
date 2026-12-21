using Erp.Core.Contracts.Inventory;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.PurchaseInventory.Services
{
    /// <summary>
    /// Purchase &amp; Inventory's side of <see cref="IStockService"/>. Sales stock moves on the server's date (the stock ledger stays in
    /// date order; the sales document keeps its own date). Runs inside the caller's transaction.
    /// </summary>
    public class SalesStockService : IStockService
    {
        private readonly IPurchaseInventoryUnitOfWork _uow;

        public SalesStockService(IPurchaseInventoryUnitOfWork uow) => _uow = uow;

        public async Task<IReadOnlyList<StockWarehouseDto>> ListWarehousesAsync() =>
            await _uow.Warehouses.Query().AsNoTracking().Where(w => !w.IsDeleted && w.IsActive).OrderBy(w => w.Code)
                .Select(w => new StockWarehouseDto(w.Id, w.Code, w.Name, w.AllowNegativeSales)).ToListAsync();

        public async Task<IReadOnlyList<StockAvailabilityDto>> GetAvailableAsync(int warehouseId, IEnumerable<int> productIds)
        {
            var ids = productIds.Distinct().ToList();
            var balances = await _uow.StockBalances.Query().AsNoTracking()
                .Where(b => b.WarehouseId == warehouseId && ids.Contains(b.ProductId)).ToListAsync();
            return ids.Select(id => balances.FirstOrDefault(b => b.ProductId == id) is { } b
                    ? new StockAvailabilityDto(id, warehouseId, b.Quantity, b.AverageCost)
                    : new StockAvailabilityDto(id, warehouseId, 0, 0)).ToList();
        }

        public async Task<string?> InventoryAccountAsync()
        {
            var account = await _uow.PostingSettings.Query().AsNoTracking().Select(s => s.InventoryAccount).FirstOrDefaultAsync();
            return string.IsNullOrWhiteSpace(account) ? null : account;
        }

        public async Task<IReadOnlyList<StockCostCorrectionDto>> ListCostCorrectionsAsync(int take)
        {
            var rows = await _uow.StockMovements.Query().AsNoTracking()
                .Where(m => m.Type == StockMovementType.NegativeStockCorrection)
                .OrderByDescending(m => m.Id).Take(Math.Clamp(take, 1, 5000)).ToListAsync();
            var ids = rows.Select(r => r.ProductId).Distinct().ToList();
            var codes = await _uow.Products.Query().AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Code);
            // The movement holds the change to stock value; the correction to cost of sales is its opposite.
            return rows.Select(m => new StockCostCorrectionDto(m.Id, m.ProductId, codes.GetValueOrDefault(m.ProductId, "?"), m.WarehouseId, m.Date,
                -m.Value, m.ReferenceNumber)).ToList();
        }

        private async Task<(Dictionary<int, Product> Products, Dictionary<int, Warehouse> Warehouses, Dictionary<string, StockMovement> Done)>
            LoadAsync(IEnumerable<string> keys, IEnumerable<int> productIds, IEnumerable<int> warehouseIds)
        {
            var keyList = keys.ToList();
            var done = await _uow.StockMovements.Query().AsNoTracking().Where(m => m.SourceKey != null && keyList.Contains(m.SourceKey))
                .ToDictionaryAsync(m => m.SourceKey!);
            var pids = productIds.Distinct().ToList();
            var products = await _uow.Products.Query().AsNoTracking().Where(p => pids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
            var wids = warehouseIds.Distinct().ToList();
            var warehouses = await _uow.Warehouses.Query().AsNoTracking().Where(w => wids.Contains(w.Id) && !w.IsDeleted).ToDictionaryAsync(w => w.Id);
            return (products, warehouses, done);
        }

        private static void CheckKeys(IEnumerable<string> keys)
        {
            var list = keys.ToList();
            if (list.Any(string.IsNullOrWhiteSpace) || list.Any(k => k.Length > 80)) throw new PiDomainException("Every stock line needs a source key (up to 80 characters).");
            if (list.Distinct(StringComparer.Ordinal).Count() != list.Count) throw new PiDomainException("A source key can appear only once.");
            // Within one call a balance is read once: a new one is not visible to a second query until saved.
        }

        /// <summary>The cost to use when nothing is in stock: the latest receipt's unit cost anywhere, else the product's purchase price.</summary>
        private async Task<decimal> LastPurchaseCostAsync(Product product)
        {
            var last = await _uow.StockMovements.Query().AsNoTracking()
                .Where(m => m.ProductId == product.Id && (m.Type == StockMovementType.Receipt || m.Type == StockMovementType.DirectPurchase))
                .OrderByDescending(m => m.Date).ThenByDescending(m => m.Id).Select(m => (decimal?)m.UnitCost).FirstOrDefaultAsync();
            return last ?? product.PurchasePrice;
        }

        public async Task<IReadOnlyList<SaleStockResult>> IssueForSaleAsync(IReadOnlyList<SaleIssueRequest> lines, string? by)
        {
            try { return await IssueCoreAsync(lines, by); }
            catch (PiDomainException ex) { throw new StockRejectedException(ex.Message); }
        }

        public async Task<IReadOnlyList<SaleStockResult>> ReturnFromSaleAsync(IReadOnlyList<SaleReturnRequest> lines, string? by)
        {
            try { return await ReturnCoreAsync(lines, by); }
            catch (PiDomainException ex) { throw new StockRejectedException(ex.Message); }
        }

        private async Task<IReadOnlyList<SaleStockResult>> IssueCoreAsync(IReadOnlyList<SaleIssueRequest> lines, string? by)
        {
            CheckKeys(lines.Select(l => l.SourceKey));
            if (lines.GroupBy(l => (l.ProductId, l.WarehouseId)).Any(g => g.Count() > 1))
                throw new PiDomainException("A product can leave a warehouse only once per call.");
            var (products, warehouses, done) = await LoadAsync(lines.Select(l => l.SourceKey), lines.Select(l => l.ProductId), lines.Select(l => l.WarehouseId));
            var today = DateTime.Today;
            var results = new List<SaleStockResult>();

            foreach (var line in lines)
            {
                if (line.Quantity <= 0) throw new PiDomainException("Every quantity must be greater than zero.");
                var product = products.GetValueOrDefault(line.ProductId) ?? throw new PiDomainException("A product on this sale was not found.");
                if (done.TryGetValue(line.SourceKey, out var m))
                {
                    if (m.Type != StockMovementType.SaleIssue || m.ProductId != line.ProductId)
                        throw new PiDomainException($"The source key {line.SourceKey} was already used for something else.");
                    results.Add(new SaleStockResult(line.SourceKey, m.ProductId, -m.Quantity, -m.Value, m.Date, true, true));
                    continue;
                }
                if (!product.IsStocked)
                {
                    results.Add(new SaleStockResult(line.SourceKey, product.Id, line.Quantity, 0, today, false, false));
                    continue;
                }
                var warehouse = warehouses.GetValueOrDefault(line.WarehouseId) ?? throw new PiDomainException("The warehouse was not found.");
                if (!warehouse.IsActive) throw new PiDomainException($"Warehouse {warehouse.Code} is inactive.");

                await StockLedger.RequireNotBackdatedAsync(_uow, product.Id, warehouse.Id, today, product.Code);
                var balance = await StockLedger.BalanceAsync(_uow, product.Id, warehouse.Id, by);
                decimal cost;
                if (warehouse.AllowNegativeSales)
                {
                    var fallback = balance.Quantity == 0 ? await LastPurchaseCostAsync(product) : 0;
                    cost = balance.IssueForSale(line.Quantity, fallback);
                }
                else cost = balance.Issue(line.Quantity, product.Code);
                var unitCost = Math.Round(cost / line.Quantity, 4, MidpointRounding.AwayFromZero);
                await _uow.StockMovements.AddAsync(new StockMovement
                {
                    ProductId = product.Id, WarehouseId = warehouse.Id, Date = today, Type = StockMovementType.SaleIssue,
                    Quantity = -line.Quantity, UnitCost = unitCost, Value = -cost, BalanceQuantity = balance.Quantity, BalanceValue = balance.Value,
                    ReferenceId = line.ReferenceId, ReferenceNumber = line.ReferenceNumber, SourceKey = line.SourceKey, CreatedBy = by
                });
                results.Add(new SaleStockResult(line.SourceKey, product.Id, line.Quantity, cost, today, true, false));
            }
            await _uow.SaveChangesAsync();
            return results;
        }

        private async Task<IReadOnlyList<SaleStockResult>> ReturnCoreAsync(IReadOnlyList<SaleReturnRequest> lines, string? by)
        {
            CheckKeys(lines.Select(l => l.SourceKey));
            if (lines.GroupBy(l => (l.ProductId, l.WarehouseId)).Any(g => g.Count() > 1))
                throw new PiDomainException("A product can come back to a warehouse only once per call.");
            var (products, warehouses, done) = await LoadAsync(lines.Select(l => l.SourceKey), lines.Select(l => l.ProductId), lines.Select(l => l.WarehouseId));
            var today = DateTime.Today;
            var results = new List<SaleStockResult>();

            foreach (var line in lines)
            {
                if (line.Quantity <= 0) throw new PiDomainException("Every quantity must be greater than zero.");
                if (line.Cost < 0) throw new PiDomainException("The cost cannot be negative.");
                var product = products.GetValueOrDefault(line.ProductId) ?? throw new PiDomainException("A product on this return was not found.");
                if (done.TryGetValue(line.SourceKey, out var m))
                {
                    if (m.Type != StockMovementType.SaleReturn || m.ProductId != line.ProductId)
                        throw new PiDomainException($"The source key {line.SourceKey} was already used for something else.");
                    results.Add(new SaleStockResult(line.SourceKey, m.ProductId, m.Quantity, m.Value, m.Date, true, true));
                    continue;
                }
                if (!product.IsStocked)
                {
                    results.Add(new SaleStockResult(line.SourceKey, product.Id, line.Quantity, 0, today, false, false));
                    continue;
                }
                var warehouse = warehouses.GetValueOrDefault(line.WarehouseId) ?? throw new PiDomainException("The warehouse was not found.");

                var balance = await StockLedger.BalanceAsync(_uow, product.Id, warehouse.Id, by);
                var correction = balance.ShortfallCorrection(line.Quantity, line.Cost);
                balance.PutBack(line.Quantity, line.Cost);
                await _uow.StockMovements.AddAsync(new StockMovement
                {
                    ProductId = product.Id, WarehouseId = warehouse.Id, Date = today, Type = StockMovementType.SaleReturn,
                    Quantity = line.Quantity, UnitCost = Math.Round(line.Cost / line.Quantity, 4, MidpointRounding.AwayFromZero), Value = line.Cost,
                    BalanceQuantity = balance.Quantity, BalanceValue = balance.Value,
                    ReferenceId = line.ReferenceId, ReferenceNumber = line.ReferenceNumber, SourceKey = line.SourceKey, CreatedBy = by
                });
                await StockLedger.CorrectShortfallAsync(_uow, balance, correction, today, line.ReferenceId, line.ReferenceNumber, by);
                results.Add(new SaleStockResult(line.SourceKey, product.Id, line.Quantity, line.Cost, today, true, false));
            }
            await _uow.SaveChangesAsync();
            return results;
        }
    }
}
