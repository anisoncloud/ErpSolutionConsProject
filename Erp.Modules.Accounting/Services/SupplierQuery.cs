using Erp.Core.Contracts.Accounting;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Accounting.Services
{
    /// <summary>Suppliers (parties of kind Supplier) for other modules.</summary>
    public class SupplierQuery : ISupplierQuery
    {
        private readonly IAccountingUnitOfWork _uow;
        public SupplierQuery(IAccountingUnitOfWork uow) => _uow = uow;

        private IQueryable<Entities.Party> Suppliers() =>
            _uow.Parties.Query().AsNoTracking().Where(p => p.Kind == PartyKind.Supplier && !p.IsDeleted);

        private static SupplierLookupDto Map(Entities.Party p) =>
            new(p.Id, p.Code, p.Name, p.ContactPerson, p.Phone, p.Email, p.PaymentTermsDays, p.IsActive, p.Address, p.Tin, p.Bin, p.PurchaseSupplierId);

        public async Task<SupplierLookupDto?> GetByIdAsync(int supplierId, CancellationToken ct = default)
        {
            var p = await Suppliers().FirstOrDefaultAsync(x => x.Id == supplierId, ct);
            return p is null ? null : Map(p);
        }

        public async Task<IReadOnlyList<SupplierLookupDto>> SearchAsync(string? term, bool activeOnly, int take, CancellationToken ct = default)
        {
            var q = Suppliers();
            if (activeOnly) q = q.Where(p => p.IsActive);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                q = q.Where(p => p.Name.Contains(t) || p.Code.Contains(t) || (p.Phone != null && p.Phone.Contains(t)));
            }
            var rows = await q.OrderBy(p => p.Name).Take(Math.Clamp(take, 1, 200)).ToListAsync(ct);
            return rows.Select(Map).ToList();
        }

        public async Task<IReadOnlyList<SupplierLookupDto>> GetByIdsAsync(IEnumerable<int> ids, CancellationToken ct = default)
        {
            var list = ids.Distinct().ToList();
            if (list.Count == 0) return new List<SupplierLookupDto>();
            var rows = await Suppliers().Where(p => list.Contains(p.Id)).ToListAsync(ct);
            return rows.Select(Map).ToList();
        }
    }
}
