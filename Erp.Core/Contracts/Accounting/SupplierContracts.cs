namespace Erp.Core.Contracts.Accounting
{
    /// <summary>
    /// An Accounting supplier (party of kind Supplier) as other modules see it. <see cref="Id"/> is the Accounting party id.
    /// <see cref="PurchaseSupplierId"/> is the Purchase &amp; Inventory directory supplier it belongs to, if any.
    /// </summary>
    public record SupplierLookupDto(int Id, string Code, string Name, string? ContactPerson, string? Phone, string? Email, int PaymentTermsDays,
        bool IsActive, string? Address = null, string? Tin = null, string? Bin = null, int? PurchaseSupplierId = null);

    /// <summary>Read-only access to Accounting's suppliers, implemented by Accounting. Purchase/Inventory never references Accounting directly.</summary>
    public interface ISupplierQuery
    {
        Task<SupplierLookupDto?> GetByIdAsync(int supplierId, CancellationToken ct = default);
        Task<IReadOnlyList<SupplierLookupDto>> SearchAsync(string? term, bool activeOnly, int take, CancellationToken ct = default);
        Task<IReadOnlyList<SupplierLookupDto>> GetByIdsAsync(IEnumerable<int> ids, CancellationToken ct = default);
    }

    /// <summary>
    /// A supplier from the Purchase &amp; Inventory directory that Accounting should know as a supplier party.
    /// <see cref="SourceSupplierId"/> is the directory id; it makes the request idempotent.
    /// </summary>
    public record SupplierPartyRequest(int SourceSupplierId, string Code, string Name, string? ContactPerson, string? Phone, string? Email,
        string? Address, string? Tin, string? Bin, int PaymentTermsDays, bool IsActive = true);

    /// <summary>
    /// Creates and links Accounting supplier parties for directory suppliers we buy from. Implemented by Accounting.
    /// It does not open a transaction of its own, so callers can include it in theirs. Refusals are <see cref="AccountingRejectedException"/>.
    /// </summary>
    public interface ISupplierPartyService
    {
        /// <summary>The party linked to this directory supplier, created (on the default payable control account) if there is none.</summary>
        Task<int> EnsureAsync(SupplierPartyRequest request, CancellationToken ct = default);
        /// <summary>Links an existing, unlinked supplier party to a directory supplier (used when importing Accounting's suppliers).</summary>
        Task LinkAsync(int partyId, int sourceSupplierId, CancellationToken ct = default);
        /// <summary>Copies the name and contact fields to the linked party. Never terms, TIN/BIN or the control account.</summary>
        Task UpdateContactAsync(int partyId, SupplierPartyRequest request, CancellationToken ct = default);
    }
}
