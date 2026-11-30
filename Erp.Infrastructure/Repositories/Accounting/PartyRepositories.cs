using Erp.Infrastructure.Data;
using Erp.Infrastructure.Repositories.Generic;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Infrastructure.Repositories.Accounting
{
    public class PartyRepository : GenericRepository<Party>, IPartyRepository
    {
        public PartyRepository(AppDbContext context) : base(context) { }

        public Task<List<Party>> ListAsync(int? companyId, PartyKind? kind = null)
        {
            var q = _dbSet.Include(p => p.ControlAccount).Where(p => !p.IsDeleted && p.CompanyId == companyId);
            if (kind is { } k) q = q.Where(p => p.Kind == k);
            return q.OrderBy(p => p.Code).ToListAsync();
        }

        public Task<Party?> GetAsync(int id, int? companyId) =>
            _dbSet.Include(p => p.ControlAccount).FirstOrDefaultAsync(p => p.Id == id && !p.IsDeleted && p.CompanyId == companyId);

        public Task<bool> CodeExistsAsync(int? companyId, PartyKind kind, string code, int? excludeId = null)
        {
            var c = code.Trim().ToUpper();
            return _dbSet.AnyAsync(p => !p.IsDeleted && p.CompanyId == companyId && p.Kind == kind && p.Code == c && p.Id != excludeId);
        }
    }

    public class OpenItemRepository : GenericRepository<OpenItem>, IOpenItemRepository
    {
        public OpenItemRepository(AppDbContext context) : base(context) { }

        public Task<OpenItem?> GetAsync(int id, int? companyId) =>
            _dbSet.Include(i => i.Party).FirstOrDefaultAsync(i => i.Id == id && !i.IsDeleted && i.CompanyId == companyId);

        public Task<List<OpenItem>> ListAsync(int? companyId, PartyKind? kind = null, int? partyId = null, bool onlyOutstanding = false)
        {
            var q = _dbSet.Include(i => i.Party).Where(i => !i.IsDeleted && i.CompanyId == companyId);
            if (kind is { } k) q = q.Where(i => i.Party!.Kind == k);
            if (partyId is int p) q = q.Where(i => i.PartyId == p);
            if (onlyOutstanding) q = q.Where(i => i.AllocatedAmount < i.OriginalAmount);
            return q.OrderBy(i => i.DocumentDate).ThenBy(i => i.Id).ToListAsync();
        }

        public Task<OpenItem?> GetByVoucherAsync(int voucherId) =>
            _dbSet.Include(i => i.Party).FirstOrDefaultAsync(i => i.VoucherId == voucherId && !i.IsDeleted);
    }
}
