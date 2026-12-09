using Erp.Core.Contracts.Inventory;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.PurchaseInventory.Services
{
    /// <summary>This module's side of <see cref="IProductCatalogQuery"/>.</summary>
    public class ProductCatalogQuery : IProductCatalogQuery
    {
        private readonly IPurchaseInventoryUnitOfWork _uow;
        public ProductCatalogQuery(IPurchaseInventoryUnitOfWork uow) => _uow = uow;

        private IQueryable<Product> Products() =>
            _uow.Products.Query().AsNoTracking().Include(p => p.UnitOfMeasure).Where(p => !p.IsDeleted);

        public static CatalogItemKind KindOf(Product p) =>
            p.IsStocked ? CatalogItemKind.Stock : p.IsService ? CatalogItemKind.Service : CatalogItemKind.NonStock;

        private static CatalogItemDto Map(Product p) =>
            new(p.Id, p.Code, p.Name, p.Barcode, p.UnitOfMeasure?.Code ?? string.Empty, KindOf(p), p.SalePrice, p.PriceIncludesVat,
                p.SalesVatCodeId, p.IsActive, p.UpdatedAt > p.CreatedAt ? p.UpdatedAt : p.CreatedAt);

        public async Task<CatalogItemDto?> GetAsync(int productId, CancellationToken ct = default)
        {
            var p = await Products().FirstOrDefaultAsync(x => x.Id == productId, ct);
            return p is null ? null : Map(p);
        }

        public async Task<IReadOnlyList<CatalogItemDto>> GetByIdsAsync(IEnumerable<int> productIds, CancellationToken ct = default)
        {
            var ids = productIds.Distinct().ToList();
            return (await Products().Where(p => ids.Contains(p.Id)).ToListAsync(ct)).Select(Map).ToList();
        }

        public async Task<CatalogItemDto?> FindByBarcodeAsync(string barcode, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(barcode)) return null;
            var b = barcode.Trim();
            var p = await Products().FirstOrDefaultAsync(x => x.Barcode == b, ct);
            return p is null ? null : Map(p);
        }

        public async Task<IReadOnlyList<CatalogItemDto>> SearchAsync(string? term, CatalogItemKind? kind, bool activeOnly, int take, CancellationToken ct = default)
        {
            var q = Products();
            if (activeOnly) q = q.Where(p => p.IsActive);
            q = kind switch
            {
                CatalogItemKind.Stock => q.Where(p => p.IsStocked),
                CatalogItemKind.Service => q.Where(p => !p.IsStocked && p.IsService),
                CatalogItemKind.NonStock => q.Where(p => !p.IsStocked && !p.IsService),
                _ => q
            };
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                q = q.Where(p => p.Name.Contains(t) || p.Code.Contains(t) || (p.Barcode != null && p.Barcode.Contains(t)));
            }
            return (await q.OrderBy(p => p.Code).Take(Math.Clamp(take, 1, 1000)).ToListAsync(ct)).Select(Map).ToList();
        }

        public async Task<IReadOnlyList<CatalogItemDto>> ListChangedSinceAsync(DateTime? sinceUtc, int take, CancellationToken ct = default)
        {
            var q = Products();
            if (sinceUtc is DateTime since) q = q.Where(p => p.CreatedAt > since || p.UpdatedAt > since);
            var rows = await q.ToListAsync(ct);
            return rows.Select(Map).OrderBy(i => i.ChangedAt).ThenBy(i => i.Id).Take(Math.Clamp(take, 1, 100_000)).ToList();
        }
    }
}
