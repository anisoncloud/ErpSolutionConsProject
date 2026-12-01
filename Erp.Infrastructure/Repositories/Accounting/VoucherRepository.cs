using Erp.Infrastructure.Data;
using Erp.Infrastructure.Repositories.Generic;
using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Infrastructure.Repositories.Accounting
{
    public class VoucherRepository : GenericRepository<Voucher>, IVoucherRepository
    {
        public VoucherRepository(AppDbContext context) : base(context) { }

        public Task<Voucher?> GetWithLinesAsync(int id, int? companyId) =>
            _dbSet.Include(v => v.Lines.OrderBy(l => l.LineNo)).ThenInclude(l => l.Account)
                .FirstOrDefaultAsync(v => v.Id == id && !v.IsDeleted && v.CompanyId == companyId);

        public async Task<(List<VoucherListItemDto> Items, int Total)> SearchAsync(int? companyId, VoucherSearchDto c)
        {
            var q = _dbSet.AsNoTracking().Where(v => !v.IsDeleted && v.CompanyId == companyId);
            if (c.VoucherType is { } type) q = q.Where(v => v.VoucherType == type);
            if (c.Status is { } status) q = q.Where(v => v.Status == status);
            if (c.From is { } from) q = q.Where(v => v.VoucherDate >= from.Date);
            if (c.To is { } to) q = q.Where(v => v.VoucherDate <= to.Date);
            if (!string.IsNullOrWhiteSpace(c.Text))
            {
                var t = c.Text.Trim();
                q = q.Where(v => (v.VoucherNo != null && v.VoucherNo.Contains(t))
                    || (v.Reference != null && v.Reference.Contains(t))
                    || (v.Narration != null && v.Narration.Contains(t)));
            }

            var total = await q.CountAsync();
            var pageSize = Math.Clamp(c.PageSize, 1, 200);
            var page = Math.Max(1, c.Page);
            var items = await q.OrderByDescending(v => v.VoucherDate).ThenByDescending(v => v.Id)
                .Skip((page - 1) * pageSize).Take(pageSize)
                .Select(v => new VoucherListItemDto
                {
                    Id = v.Id, VoucherType = v.VoucherType, VoucherNo = v.VoucherNo, VoucherDate = v.VoucherDate,
                    Reference = v.Reference, Narration = v.Narration, Status = v.Status, CreatedBy = v.CreatedBy,
                    TotalDebit = v.Lines.Sum(l => l.Debit)
                })
                .ToListAsync();
            return (items, total);
        }

        public Task<Voucher?> FindBySourceAsync(int? companyId, string sourceModule, string sourceKey) =>
            _dbSet.FirstOrDefaultAsync(v => !v.IsDeleted && v.CompanyId == companyId && v.SourceModule == sourceModule && v.SourceKey == sourceKey);

        public Task<List<TaxLineRow>> GetTaxLinesAsync(int? companyId, DateTime from, DateTime to) =>
            _dbSet.AsNoTracking()
                .Where(v => !v.IsDeleted && v.CompanyId == companyId && v.Status == VoucherStatus.Posted && v.ReversesVoucherId == null
                            && v.VoucherDate >= from && v.VoucherDate <= to)
                .SelectMany(v => v.Lines.Where(l => l.IsTaxLine && l.TaxCodeId != null).Select(l => new TaxLineRow
                {
                    VoucherId = v.Id, VoucherNo = v.VoucherNo!, VoucherType = v.VoucherType, VoucherDate = v.VoucherDate, Reference = v.Reference,
                    PartyId = v.Lines.Where(x => x.PartyId != null).Select(x => x.PartyId).FirstOrDefault(),
                    TaxCodeId = l.TaxCodeId!.Value, TaxBase = l.TaxBase, TaxRate = l.TaxRate, Debit = l.Debit, Credit = l.Credit
                }))
                .OrderBy(r => r.VoucherDate).ThenBy(r => r.VoucherNo)
                .ToListAsync();
    }
}
