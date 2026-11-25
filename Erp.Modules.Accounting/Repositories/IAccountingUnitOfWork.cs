using Erp.Core.Interfaces;
using Erp.Modules.Accounting.Entities;

namespace Erp.Modules.Accounting.Repositories
{
    /// <summary>
    /// Accounting's unit of work. Repositories are implemented in Erp.Infrastructure/Repositories/Accounting.
    /// </summary>
    public interface IAccountingUnitOfWork : IUnitOfWork
    {
        IAccountRepository Accounts { get; }
        IFiscalYearRepository FiscalYears { get; }
        IFiscalPeriodRepository FiscalPeriods { get; }
        IGenericRepository<AuditLog> AuditLogs { get; }
    }
}
