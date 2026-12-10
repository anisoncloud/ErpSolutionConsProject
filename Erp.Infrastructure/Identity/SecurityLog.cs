using Erp.Core.Identity;
using Erp.Core.Pagination;
using Erp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Erp.Infrastructure.Identity
{
    /// <summary>Who did what to which user or role, from where. Append-only.</summary>
    public interface ISecurityLog
    {
        Task WriteAsync(string type, string? actor, string? targetUser = null, string? targetRole = null, string? details = null, string? ip = null);
        Task<PagedResult<SecurityEvent>> SearchAsync(string? term, string? type, DateTime? from, DateTime? to, int page, int pageSize = 50);
    }

    public class SecurityLog : ISecurityLog
    {
        private readonly AppDbContext _db;
        public SecurityLog(AppDbContext db) => _db = db;

        private static string? Cut(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];

        public async Task WriteAsync(string type, string? actor, string? targetUser = null, string? targetRole = null, string? details = null, string? ip = null)
        {
            // A separate entry, saved at once: whatever else the context tracks has already been saved by the Identity managers.
            _db.Set<SecurityEvent>().Add(new SecurityEvent
            {
                At = DateTime.UtcNow, Type = type, Actor = Cut(actor, 256), TargetUser = Cut(targetUser, 256), TargetRole = Cut(targetRole, 256),
                Details = Cut(details, 2000), IpAddress = Cut(ip, 64)
            });
            await _db.SaveChangesAsync();
        }

        public async Task<PagedResult<SecurityEvent>> SearchAsync(string? term, string? type, DateTime? from, DateTime? to, int page, int pageSize = 50)
        {
            var q = _db.Set<SecurityEvent>().AsNoTracking();
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                q = q.Where(e => (e.Actor != null && e.Actor.Contains(t)) || (e.TargetUser != null && e.TargetUser.Contains(t))
                                 || (e.TargetRole != null && e.TargetRole.Contains(t)) || (e.IpAddress != null && e.IpAddress.Contains(t)));
            }
            if (!string.IsNullOrWhiteSpace(type)) q = q.Where(e => e.Type == type);
            if (from is DateTime f) { var fu = f.Date.ToUniversalTime(); q = q.Where(e => e.At >= fu); }
            if (to is DateTime u) { var tu = u.Date.AddDays(1).ToUniversalTime(); q = q.Where(e => e.At < tu); }
            page = Math.Max(page, 1);
            var total = await q.CountAsync();
            var items = await q.OrderByDescending(e => e.At).ThenByDescending(e => e.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
            return new PagedResult<SecurityEvent> { Items = items, TotalCount = total, PageNumber = page, PageSize = pageSize, SearchTerm = term };
        }
    }
}
