using Erp.Infrastructure.Data;
using Erp.Infrastructure.Repositories.Generic;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Infrastructure.Repositories.Accounting
{
    public class AccountRepository : GenericRepository<Account>, IAccountRepository
    {
        public AccountRepository(AppDbContext context) : base(context) { }

        public Task<List<Account>> ListAsync(int? companyId) =>
            _dbSet.Where(a => !a.IsDeleted && a.CompanyId == companyId)
                .OrderBy(a => a.Code)
                .ToListAsync();

        public Task<Account?> GetAsync(int id, int? companyId) =>
            _dbSet.FirstOrDefaultAsync(a => a.Id == id && !a.IsDeleted && a.CompanyId == companyId);

        public Task<bool> CodeExistsAsync(int? companyId, string code, int? excludeId = null)
        {
            var normalized = code.Trim();
            return _dbSet.AnyAsync(a => !a.IsDeleted && a.CompanyId == companyId && a.Code == normalized
                && (excludeId == null || a.Id != excludeId));
        }
    }

    public class FiscalYearRepository : GenericRepository<FiscalYear>, IFiscalYearRepository
    {
        public FiscalYearRepository(AppDbContext context) : base(context) { }

        public Task<List<FiscalYear>> ListAsync(int? companyId) =>
            _dbSet.Where(y => !y.IsDeleted && y.CompanyId == companyId)
                .OrderByDescending(y => y.StartDate)
                .ToListAsync();

        public Task<FiscalYear?> GetWithPeriodsAsync(int id, int? companyId) =>
            _dbSet.Include(y => y.Periods.Where(p => !p.IsDeleted).OrderBy(p => p.PeriodNumber))
                .FirstOrDefaultAsync(y => y.Id == id && !y.IsDeleted && y.CompanyId == companyId);

        public Task<bool> OverlapsAsync(int? companyId, DateTime start, DateTime end) =>
            _dbSet.AnyAsync(y => !y.IsDeleted && y.CompanyId == companyId && y.StartDate <= end && start <= y.EndDate);
    }

    public class FiscalPeriodRepository : GenericRepository<FiscalPeriod>, IFiscalPeriodRepository
    {
        public FiscalPeriodRepository(AppDbContext context) : base(context) { }

        public Task<FiscalPeriod?> GetAsync(int id, int? companyId) =>
            _dbSet.Include(p => p.FiscalYear)
                .FirstOrDefaultAsync(p => p.Id == id && !p.IsDeleted && p.CompanyId == companyId);

        public Task<FiscalPeriod?> FindForDateAsync(int? companyId, DateTime date)
        {
            var d = date.Date;
            return _dbSet.FirstOrDefaultAsync(p => !p.IsDeleted && p.CompanyId == companyId
                && p.StartDate <= d && d <= p.EndDate);
        }
    }
}
