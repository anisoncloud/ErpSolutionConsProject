using Erp.Infrastructure.Data;
using Erp.Infrastructure.Repositories.Generic;
using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Infrastructure.Repositories.Accounting
{
    public class LedgerRepository : GenericRepository<LedgerEntry>, ILedgerRepository
    {
        public LedgerRepository(AppDbContext context) : base(context) { }

        public Task<List<AccountTotals>> GetTotalsAsync(int? companyId, DateTime from, DateTime to, int? accountId = null, bool excludeClosing = false)
        {
            var f = from.Date;
            var t = to.Date;
            var q = _dbSet.AsNoTracking().Where(e => !e.IsDeleted && e.CompanyId == companyId && e.PostingDate <= t);
            if (accountId is int id) q = q.Where(e => e.AccountId == id);
            if (excludeClosing) q = q.Where(e => !e.IsClosing);
            return q.GroupBy(e => e.AccountId)
                .Select(g => new AccountTotals
                {
                    AccountId = g.Key,
                    OpenDebit = g.Where(x => x.PostingDate < f).Sum(x => x.Debit),
                    OpenCredit = g.Where(x => x.PostingDate < f).Sum(x => x.Credit),
                    PeriodDebit = g.Where(x => x.PostingDate >= f).Sum(x => x.Debit),
                    PeriodCredit = g.Where(x => x.PostingDate >= f).Sum(x => x.Credit)
                })
                .ToListAsync();
        }

        public async Task<List<LedgerEntryDto>> GetEntriesAsync(int? companyId, DateTime from, DateTime to, int? accountId, int take)
        {
            var f = from.Date;
            var t = to.Date;
            var q = _dbSet.AsNoTracking().Where(e => !e.IsDeleted && e.CompanyId == companyId && e.PostingDate >= f && e.PostingDate <= t);
            if (accountId is int id) q = q.Where(e => e.AccountId == id);
            return await q.OrderBy(e => e.PostingDate).ThenBy(e => e.VoucherId).ThenBy(e => e.Id)
                .Take(take + 1)
                .Select(e => new LedgerEntryDto
                {
                    Date = e.PostingDate, VoucherId = e.VoucherId, VoucherNo = e.VoucherNo, Narration = e.Narration,
                    AccountId = e.AccountId, AccountCode = e.Account!.Code, AccountName = e.Account.Name,
                    Debit = e.Debit, Credit = e.Credit
                })
                .ToListAsync();
        }

        public Task<List<BankLedgerItemDto>> GetBankItemsAsync(int? companyId, int accountId) =>
            (from e in _dbSet.AsNoTracking()
             join v in _context.Set<Voucher>() on e.VoucherId equals v.Id
             where !e.IsDeleted && e.CompanyId == companyId && e.AccountId == accountId
             orderby e.PostingDate, e.Id
             select new BankLedgerItemDto
             {
                 Id = e.Id, Date = e.PostingDate, VoucherId = e.VoucherId, VoucherNo = e.VoucherNo, Reference = v.Reference,
                 Narration = e.Narration, Net = e.Debit - e.Credit
             }).ToListAsync();
    }
}
