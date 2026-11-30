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
        IVoucherRepository Vouchers { get; }
        IGenericRepository<AuditLog> AuditLogs { get; }
        IGenericRepository<VoucherSequence> VoucherSequences { get; }
        ILedgerRepository LedgerEntries { get; }
        IPartyRepository Parties { get; }
        IGenericRepository<BankAccount> BankAccounts { get; }
        IGenericRepository<BankStatement> BankStatements { get; }
        IGenericRepository<BankStatementLine> BankLines { get; }
        IGenericRepository<BankMatch> BankMatches { get; }
        IGenericRepository<Cheque> Cheques { get; }
        IGenericRepository<BankReconciliation> BankReconciliations { get; }
        IGenericRepository<TaxCode> TaxCodes { get; }
        IOpenItemRepository OpenItems { get; }
        IGenericRepository<Allocation> Allocations { get; }
        IGenericRepository<ApprovalRecord> ApprovalRecords { get; }
    }
}
