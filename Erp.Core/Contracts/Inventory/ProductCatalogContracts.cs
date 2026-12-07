namespace Erp.Core.Contracts.Inventory
{
    [System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<CatalogItemKind>))]
    public enum CatalogItemKind
    {
        /// <summary>Kept in stock.</summary>
        Stock = 1,
        /// <summary>Goods that are not kept in stock.</summary>
        NonStock = 2,
        /// <summary>A service: sold only at a price agreed with the customer.</summary>
        Service = 3
    }

    /// <summary>
    /// A product as other modules see it. <see cref="SellingPrice"/> includes VAT when <see cref="PriceIncludesVat"/>.
    /// <see cref="VatCodeId"/> is Accounting's output VAT code, or null for "use the seller's default". <see cref="ChangedAt"/> (UTC) is
    /// the last time anything on it changed, for keeping a copy up to date.
    /// </summary>
    public record CatalogItemDto(int Id, string Code, string Name, string? Barcode, string UnitCode, CatalogItemKind Kind,
        decimal SellingPrice, bool PriceIncludesVat, int? VatCodeId, bool IsActive, DateTime ChangedAt);

    /// <summary>Read-only access to the product catalog, implemented by Purchase &amp; Inventory.</summary>
    public interface IProductCatalogQuery
    {
        Task<CatalogItemDto?> GetAsync(int productId, CancellationToken ct = default);
        Task<IReadOnlyList<CatalogItemDto>> GetByIdsAsync(IEnumerable<int> productIds, CancellationToken ct = default);
        Task<CatalogItemDto?> FindByBarcodeAsync(string barcode, CancellationToken ct = default);
        /// <summary>By code, name or barcode; null <paramref name="kind"/> for every kind.</summary>
        Task<IReadOnlyList<CatalogItemDto>> SearchAsync(string? term, CatalogItemKind? kind, bool activeOnly, int take, CancellationToken ct = default);
        /// <summary>Items changed after <paramref name="sinceUtc"/> (all when null), oldest change first, inactive ones included.</summary>
        Task<IReadOnlyList<CatalogItemDto>> ListChangedSinceAsync(DateTime? sinceUtc, int take, CancellationToken ct = default);
    }
}
