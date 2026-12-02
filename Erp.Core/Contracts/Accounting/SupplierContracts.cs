namespace Erp.Core.Contracts.Accounting
{
    /// <summary>A supplier as other modules see it. <see cref="Id"/> is the Accounting party id: there is one supplier master, and it lives in Accounting.</summary>
    public record SupplierLookupDto(int Id, string Code, string Name, string? ContactPerson, string? Phone, string? Email, int PaymentTermsDays, bool IsActive);

    /// <summary>Read-only access to suppliers, implemented by Accounting. Purchase/Inventory never references Accounting directly.</summary>
    public interface ISupplierQuery
    {
        Task<SupplierLookupDto?> GetByIdAsync(int supplierId, CancellationToken ct = default);
        Task<IReadOnlyList<SupplierLookupDto>> SearchAsync(string? term, bool activeOnly, int take, CancellationToken ct = default);
        Task<IReadOnlyList<SupplierLookupDto>> GetByIdsAsync(IEnumerable<int> ids, CancellationToken ct = default);
    }
}
