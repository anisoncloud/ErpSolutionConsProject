using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.PurchaseInventory.Services
{
    /// <summary>
    /// The shared steps of every stock change. Call inside the document's transaction, and touch each product only once per
    /// document (a new balance is not visible to a second query until saved).
    /// </summary>
    internal static class StockLedger
    {
        public static async Task<StockBalance> BalanceAsync(IPurchaseInventoryUnitOfWork uow, int productId, int warehouseId, string? by)
        {
            var balance = await uow.StockBalances.Query().FirstOrDefaultAsync(b => b.ProductId == productId && b.WarehouseId == warehouseId);
            if (balance is null)
            {
                balance = new StockBalance { ProductId = productId, WarehouseId = warehouseId, CreatedBy = by };
                await uow.StockBalances.AddAsync(balance);
            }
            return balance;
        }

        /// <summary>Writes the movement for a change already made to <paramref name="balance"/>. Quantity and value are signed.</summary>
        public static Task RecordAsync(IPurchaseInventoryUnitOfWork uow, StockBalance balance, StockMovementType type, DateTime date,
            decimal quantity, decimal unitCost, decimal value, int referenceId, string referenceNumber, string? by) =>
            uow.StockMovements.AddAsync(new StockMovement
            {
                ProductId = balance.ProductId, WarehouseId = balance.WarehouseId, Date = date, Type = type,
                Quantity = quantity, UnitCost = unitCost, Value = value,
                BalanceQuantity = balance.Quantity, BalanceValue = balance.Value,
                ReferenceId = referenceId, ReferenceNumber = referenceNumber, CreatedBy = by
            });

        /// <summary>
        /// Settles a shortfall worked out by <see cref="StockBalance.ShortfallCorrection"/> after goods came in: adjusts the balance and
        /// writes a <see cref="StockMovementType.NegativeStockCorrection"/> movement (no quantity) for Sales to post to cost of sales.
        /// </summary>
        public static async Task CorrectShortfallAsync(IPurchaseInventoryUnitOfWork uow, StockBalance balance, decimal correction, DateTime date,
            int referenceId, string referenceNumber, string? by)
        {
            if (correction == 0) return;
            balance.ApplyCorrection(correction);
            await RecordAsync(uow, balance, StockMovementType.NegativeStockCorrection, date, 0, 0, -correction, referenceId, referenceNumber, by);
        }

        /// <summary>
        /// Stock cannot leave on a date before the product's latest movement in that warehouse; otherwise a report "as of"
        /// an earlier date could show less than nothing.
        /// </summary>
        public static async Task RequireNotBackdatedAsync(IPurchaseInventoryUnitOfWork uow, int productId, int warehouseId, DateTime date, string productCode)
        {
            var later = await uow.StockMovements.Query().AsNoTracking()
                .Where(m => m.ProductId == productId && m.WarehouseId == warehouseId && m.Date > date)
                .Select(m => (DateTime?)m.Date).MaxAsync();
            if (later is DateTime d)
                throw new PiDomainException($"{productCode} has stock movements up to {d:yyyy-MM-dd}, so stock cannot leave on an earlier date.");
        }

        /// <summary>One transaction per operation (it saves at the end); a clash with another user becomes a message to try again.</summary>
        public static async Task<int> InTransactionAsync(IPurchaseInventoryUnitOfWork uow, Func<Task<int>> operation)
        {
            try
            {
                return await uow.ExecuteInTransactionAsync(operation);
            }
            catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException
                || ex.InnerException?.Message.Contains("IX_Sequence", StringComparison.OrdinalIgnoreCase) == true
                || ex.InnerException?.Message.Contains("IX_StockBalance", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new PiDomainException("Someone else saved at the same moment. Please try again.");
            }
        }
    }
}
