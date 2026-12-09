namespace Erp.Core.Contracts.Inventory
{
    /// <summary>The stock side refused (not enough stock where negative is not allowed, unknown product, ...). Safe to show.</summary>
    public class StockRejectedException : Exception
    {
        public StockRejectedException(string message) : base(message) { }
    }

    public record StockWarehouseDto(int Id, string Code, string Name, bool AllowNegativeSales);

    public record StockAvailabilityDto(int ProductId, int WarehouseId, decimal Quantity, decimal AverageCost);

    /// <summary>
    /// One line of goods leaving for a sale. <see cref="SourceKey"/> (unique, e.g. <c>DN:12:L34</c>) makes it idempotent: sending the
    /// same key again returns the first result without moving stock again. <see cref="ReferenceId"/>/<see cref="ReferenceNumber"/> name
    /// the sales document on the stock card.
    /// </summary>
    public record SaleIssueRequest(string SourceKey, int ProductId, int WarehouseId, decimal Quantity, int ReferenceId, string ReferenceNumber);

    /// <summary>Goods coming back from a sale with exactly the cost they left with.</summary>
    public record SaleReturnRequest(string SourceKey, int ProductId, int WarehouseId, decimal Quantity, decimal Cost, int ReferenceId, string ReferenceNumber);

    /// <summary>
    /// What moved. <see cref="Cost"/> is the stock value taken out (issue) or put back (return), positive; 0 and
    /// <see cref="Stocked"/> = false for an item that is not stocked (nothing moved). <see cref="Date"/> is the stock date: the server's
    /// date when it moved, whatever the sales document's date.
    /// </summary>
    public record SaleStockResult(string SourceKey, int ProductId, decimal Quantity, decimal Cost, DateTime Date, bool Stocked, bool AlreadyDone);

    /// <summary>
    /// Cost of sales to correct because goods arrived after units were sold below zero. Positive: the sold units cost more than was
    /// charged (debit cost of sales, credit inventory); negative: the reverse.
    /// </summary>
    public record StockCostCorrectionDto(int MovementId, int ProductId, string ProductCode, int WarehouseId, DateTime Date, decimal Amount, string ReferenceNumber);

    /// <summary>
    /// Stock for the Sales module, implemented by Purchase &amp; Inventory on its own stock ledger (weighted average cost).
    /// Issues and returns must be called <b>inside the caller's transaction</b> (they share its unit of work and save, but never open
    /// a transaction of their own), so a refusal undoes the sales document too.
    /// Sales issues may take a balance below zero when the warehouse allows it; Purchase &amp; Inventory's own issues never can.
    /// </summary>
    public interface IStockService
    {
        Task<IReadOnlyList<StockWarehouseDto>> ListWarehousesAsync();
        Task<IReadOnlyList<StockAvailabilityDto>> GetAvailableAsync(int warehouseId, IEnumerable<int> productIds);
        Task<IReadOnlyList<SaleStockResult>> IssueForSaleAsync(IReadOnlyList<SaleIssueRequest> lines, string? by);
        Task<IReadOnlyList<SaleStockResult>> ReturnFromSaleAsync(IReadOnlyList<SaleReturnRequest> lines, string? by);
        /// <summary>Purchase &amp; Inventory's inventory account (its posting settings), or null when not set.</summary>
        Task<string?> InventoryAccountAsync();
        /// <summary>The newest negative-stock cost corrections.</summary>
        Task<IReadOnlyList<StockCostCorrectionDto>> ListCostCorrectionsAsync(int take);
    }
}
