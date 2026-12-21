using Erp.Core.Contracts.Inventory;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.PurchaseInventory.Services
{
    /// <summary>
    /// Warehouses created for construction projects. The Construction module checks its own permission before calling, so
    /// <c>PI.Warehouse.Manage</c> is not required here.
    /// </summary>
    public class SiteStoreService : ISiteStoreService
    {
        private readonly IPurchaseInventoryUnitOfWork _uow;
        public SiteStoreService(IPurchaseInventoryUnitOfWork uow) => _uow = uow;

        public async Task<int> EnsureStoreAsync(string code, string name, string? address, string? by)
        {
            code = (code ?? "").Trim().ToUpperInvariant();
            name = (name ?? "").Trim();
            if (code.Length == 0 || code.Length > 20) throw new StockRejectedException("A store code of 1 to 20 characters is needed.");
            if (name.Length == 0) throw new StockRejectedException("The store needs a name.");
            if (name.Length > 100) name = name[..100];

            var existing = await _uow.Warehouses.Query().FirstOrDefaultAsync(w => w.Code == code && !w.IsDeleted);
            if (existing is not null)
            {
                if (!existing.IsActive) { existing.IsActive = true; existing.UpdatedBy = by; existing.UpdatedAt = DateTime.UtcNow; await _uow.SaveChangesAsync(); }
                return existing.Id;
            }
            // A site store is used by the purchase and issue screens only; sales never take its stock below zero.
            var store = new Warehouse { Code = code, Name = name, Address = Trim(address), AllowNegativeSales = false, CreatedBy = by };
            await _uow.Warehouses.AddAsync(store);
            await _uow.SaveChangesAsync();
            return store.Id;
        }

        public async Task UpdateStoreAsync(int warehouseId, string name, string? address, string? by)
        {
            var store = await _uow.Warehouses.GetByIdAsync(warehouseId) ?? throw new StockRejectedException("The site store was not found.");
            name = (name ?? "").Trim();
            if (name.Length == 0) throw new StockRejectedException("The store needs a name.");
            store.Name = name.Length > 100 ? name[..100] : name;
            store.Address = Trim(address);
            store.UpdatedBy = by;
            store.UpdatedAt = DateTime.UtcNow;
            await _uow.SaveChangesAsync();
        }

        private static string? Trim(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            text = text.Trim();
            return text.Length > 300 ? text[..300] : text;
        }
    }
}
