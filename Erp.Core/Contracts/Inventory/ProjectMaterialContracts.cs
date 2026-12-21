namespace Erp.Core.Contracts.Inventory
{
    /// <summary>
    /// Which construction projects a material report covers. Purchases: direct purchases tagged with one of the projects or made
    /// into one of the stores, and goods receipts into one of the stores. Issues: issues tagged with one of the projects.
    /// Dates are inclusive; empty means no limit.
    /// </summary>
    public record ProjectMaterialFilter(IReadOnlyCollection<int> ProjectIds, IReadOnlyCollection<int> WarehouseIds, DateTime? From = null, DateTime? To = null);

    /// <summary>One posted purchase line. <see cref="ProjectId"/>: the direct purchase's project; for a receipt, empty (its store's project).</summary>
    public record MaterialPurchaseLine(DateTime Date, string Source, int DocumentId, string Number, int? ProjectId, int WarehouseId, string Seller,
        bool HasSupplier, int ProductId, string ProductCode, string ProductName, string? Unit, bool IsStocked, decimal Quantity, decimal Rate,
        decimal Amount, decimal? Trucks, string? VehicleNo, string? ChallanNo);

    /// <summary>One posted stock issue line, valued at the average cost of the day it was issued.</summary>
    public record MaterialIssueLine(DateTime Date, int IssueId, string Number, int? ProjectId, string? WorkArea, string IssuedTo,
        int ProductId, string ProductCode, string ProductName, string? Unit, decimal Quantity, decimal Value);

    /// <summary>A store's movement of one product over a period. Other = adjustments, sales and corrections.</summary>
    public record MaterialBalanceRow(int ProductId, string ProductCode, string ProductName, string? Unit, decimal Opening, decimal Received,
        decimal Issued, decimal Other, decimal Closing, decimal ClosingValue);

    /// <summary>Purchase &amp; Inventory's figures for construction projects (implemented in Purchase &amp; Inventory).</summary>
    public interface IProjectMaterialReport
    {
        /// <summary>Posted (not reversed) direct purchase and goods receipt lines, oldest first.</summary>
        Task<IReadOnlyList<MaterialPurchaseLine>> PurchaseLinesAsync(ProjectMaterialFilter filter);
        /// <summary>Posted (not reversed) issue lines, oldest first.</summary>
        Task<IReadOnlyList<MaterialIssueLine>> IssueLinesAsync(ProjectMaterialFilter filter);
        /// <summary>Opening, received, issued, other and closing per product of one store, from its movement ledger.</summary>
        Task<IReadOnlyList<MaterialBalanceRow>> BalanceAsync(int warehouseId, DateTime from, DateTime to);
    }
}
