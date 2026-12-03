using Erp.Core.Contracts.Accounting;
using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.PurchaseInventory.Services
{
    /// <summary>Reads the supplier directory for the other services of this module.</summary>
    public class SupplierLookup
    {
        private readonly IPurchaseInventoryUnitOfWork _uow;
        public SupplierLookup(IPurchaseInventoryUnitOfWork uow) => _uow = uow;

        private IQueryable<Supplier> All() => _uow.Suppliers.Query().AsNoTracking().Include(s => s.Contacts).Where(s => !s.IsDeleted);

        private static SupplierRef Map(Supplier s) =>
            new(s.Id, s.Code, s.Name, s.PrimaryContact?.Name, s.Phone ?? s.PrimaryContact?.Phone, s.Email ?? s.PrimaryContact?.Email,
                s.PaymentTermsDays, s.IsActive, s.AccountingPartyId);

        public async Task<SupplierRef?> GetByIdAsync(int id)
        {
            var s = await All().FirstOrDefaultAsync(x => x.Id == id);
            return s is null ? null : Map(s);
        }

        public async Task<IReadOnlyList<SupplierRef>> SearchAsync(string? term, bool activeOnly, int take)
        {
            var q = All();
            if (activeOnly) q = q.Where(s => s.IsActive);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                q = q.Where(s => s.Name.Contains(t) || s.Code.Contains(t) || (s.Phone != null && s.Phone.Contains(t)));
            }
            return (await q.OrderBy(s => s.Name).Take(Math.Clamp(take, 1, 500)).ToListAsync()).Select(Map).ToList();
        }

        public async Task<IReadOnlyList<SupplierRef>> GetByIdsAsync(IEnumerable<int> ids)
        {
            var list = ids.Distinct().ToList();
            if (list.Count == 0) return new List<SupplierRef>();
            return (await All().Where(s => list.Contains(s.Id)).ToListAsync()).Select(Map).ToList();
        }

        public async Task<List<SupplierOptionDto>> OptionsAsync(string? term = null, int take = 500) =>
            (await SearchAsync(term, activeOnly: true, take)).Select(s => new SupplierOptionDto(s.Id, s.Code, s.Name, s.IsProspect)).ToList();
    }

    /// <summary>
    /// Turns a prospect into a supplier: makes sure Accounting has a supplier party for it and records the link. Runs inside the
    /// caller's transaction (Accounting does not open one of its own), so an order is never approved without its supplier existing
    /// in Accounting. Without Accounting it does nothing: the module still works on its own.
    /// </summary>
    public static class SupplierPromotion
    {
        public static SupplierPartyRequest Request(Supplier s)
        {
            var contact = s.PrimaryContact;
            return new SupplierPartyRequest(s.Id, s.Code, s.Name, contact?.Name, s.Phone ?? contact?.Phone, s.Email ?? contact?.Email,
                s.Address, s.Tin, s.Bin, s.PaymentTermsDays, s.IsActive);
        }

        /// <summary>The Accounting party id, or null when Accounting is not available.</summary>
        public static async Task<int?> EnsureAsync(IPurchaseInventoryUnitOfWork uow, ISupplierPartyService? accounting, int supplierId, string? by)
        {
            var supplier = await uow.Suppliers.Query().Include(s => s.Contacts).FirstOrDefaultAsync(s => s.Id == supplierId && !s.IsDeleted)
                           ?? throw new PiDomainException("The supplier was not found in the supplier directory.");
            if (supplier.AccountingPartyId is int known) return known;
            if (accounting is null) return null;

            int partyId;
            try { partyId = await accounting.EnsureAsync(Request(supplier)); }
            catch (AccountingRejectedException ex) { throw new PiDomainException($"{supplier.Name} could not be added as a supplier in Accounting: {ex.Message}"); }
            supplier.MarkSupplier(partyId, DateTime.UtcNow, by);
            await uow.SaveChangesAsync();
            return partyId;
        }
    }
}
