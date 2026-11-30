using Erp.Infrastructure.Data;
using Erp.Infrastructure.Repositories.Generic;
using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Infrastructure.Repositories.Accounting
{
    public class AuditLogRepository : GenericRepository<AuditLog>, IAuditLogRepository
    {
        public AuditLogRepository(AppDbContext context) : base(context) { }

        public async Task<(List<AuditLog> Items, int Total)> SearchAsync(int? companyId, AuditSearchDto c, int skip, int take)
        {
            var q = _dbSet.AsNoTracking().Where(a => a.CompanyId == companyId);
            if (c.From is { } from) q = q.Where(a => a.At >= from.Date);
            if (c.To is { } to) q = q.Where(a => a.At < to.Date.AddDays(1));
            if (!string.IsNullOrWhiteSpace(c.User)) { var u = c.User.Trim(); q = q.Where(a => a.UserName != null && a.UserName.Contains(u)); }
            if (!string.IsNullOrWhiteSpace(c.EntityName)) q = q.Where(a => a.EntityName == c.EntityName);
            if (!string.IsNullOrWhiteSpace(c.Action)) q = q.Where(a => a.Action == c.Action);
            if (!string.IsNullOrWhiteSpace(c.EntityId)) { var id = c.EntityId.Trim(); q = q.Where(a => a.EntityId == id); }
            var total = await q.CountAsync();
            var items = await q.OrderByDescending(a => a.At).ThenByDescending(a => a.Id).Skip(skip).Take(take).ToListAsync();
            return (items, total);
        }

        public Task<List<string>> DistinctAsync(int? companyId, bool entityNames) =>
            (entityNames ? _dbSet.Where(a => a.CompanyId == companyId).Select(a => a.EntityName) : _dbSet.Where(a => a.CompanyId == companyId).Select(a => a.Action))
                .Distinct().OrderBy(x => x).ToListAsync();
    }
}
