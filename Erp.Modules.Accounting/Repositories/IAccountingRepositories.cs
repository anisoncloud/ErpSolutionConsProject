using Erp.Core.Interfaces;
using Erp.Modules.Accounting.Entities;

namespace Erp.Modules.Accounting.Repositories
{
    public interface IAccountRepository : IGenericRepository<Account>
    {
        /// <summary>All non-deleted accounts of the company, tracked (the chart is small; trees are built in memory).</summary>
        Task<List<Account>> ListAsync(int? companyId);
        Task<Account?> GetAsync(int id, int? companyId);
        Task<bool> CodeExistsAsync(int? companyId, string code, int? excludeId = null);
    }

    public interface IFiscalYearRepository : IGenericRepository<FiscalYear>
    {
        Task<List<FiscalYear>> ListAsync(int? companyId);
        Task<FiscalYear?> GetWithPeriodsAsync(int id, int? companyId);
        Task<bool> OverlapsAsync(int? companyId, DateTime start, DateTime end);
    }

    public interface IFiscalPeriodRepository : IGenericRepository<FiscalPeriod>
    {
        Task<FiscalPeriod?> GetAsync(int id, int? companyId);
        Task<FiscalPeriod?> FindForDateAsync(int? companyId, DateTime date);
    }
}
