using Erp.Core.Interfaces;
using Erp.Infrastructure.Repositories.Accounting;
using Erp.Infrastructure.Repositories.CRM;
using Erp.Infrastructure.Repositories.Generic;
using Erp.Infrastructure.Repositories.HRM;
using Erp.Infrastructure.Repositories.TPM;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Repositories;
using Erp.Modules.CRM.Repositories;
using Erp.Modules.HRM.Entities;
using Erp.Modules.HRM.Repositories;
using Erp.Modules.TPM.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System;
using System.Collections.Generic;
using System.Text;

namespace Erp.Infrastructure.Data
{
    public class UnitOfWork : IHrmUnitOfWork, ITpmUnitOfWork, ICrmUnitOfWork, IAccountingUnitOfWork, IDisposable
    {
        private readonly AppDbContext _context;
        private IDbContextTransaction? _transaction;
        public IDesignationRepository Designations { get; }
        public IDepartmentRepository Departments { get; }
        public IEmployeeRepository Employees { get; }
        public ICompanyRepository Companies { get; }
        public IProjectItemRepository ProjectItems { get; }
        public IProjectTaskRepository ProjectTasks { get; }
        public ITaskRevisionRepository TaskRevisions { get; }
        public IMotherCompanyRepository MotherCompanys { get; }
        public ICrmCompanyRepository CrmCompanies { get; }
        public ICrmContactRepository CrmContacts { get; }
        public IDomainRepository Domains {  get; }

        private ILeavePolicyRepository? _leavePolicies;
        private ILeaveEntitlementRepository? _leaveEntitlements;
        private ILeaveApplicationRepository? _leaveApplications;
        private IHolidayRepository? _holidays;
        private IGenericRepository<CompensationGrant>? _compensationGrants;
        private IAccountRepository? _accounts;
        private IFiscalYearRepository? _fiscalYears;
        private IFiscalPeriodRepository? _fiscalPeriods;
        private IGenericRepository<AuditLog>? _auditLogs;
        private IVoucherRepository? _vouchers;
        private IGenericRepository<VoucherSequence>? _voucherSequences;
        private IGenericRepository<TaxCode>? _taxCodes;
        public IGenericRepository<TaxCode> TaxCodes => _taxCodes ??= new GenericRepository<TaxCode>(_context);
        private IGenericRepository<BankAccount>? _bankAccounts;
        private IGenericRepository<BankStatement>? _bankStatements;
        private IGenericRepository<BankStatementLine>? _bankLines;
        private IGenericRepository<BankMatch>? _bankMatches;
        private IGenericRepository<Cheque>? _cheques;
        private IGenericRepository<BankReconciliation>? _bankReconciliations;
        public IGenericRepository<BankAccount> BankAccounts => _bankAccounts ??= new GenericRepository<BankAccount>(_context);
        public IGenericRepository<BankStatement> BankStatements => _bankStatements ??= new GenericRepository<BankStatement>(_context);
        public IGenericRepository<BankStatementLine> BankLines => _bankLines ??= new GenericRepository<BankStatementLine>(_context);
        public IGenericRepository<BankMatch> BankMatches => _bankMatches ??= new GenericRepository<BankMatch>(_context);
        public IGenericRepository<Cheque> Cheques => _cheques ??= new GenericRepository<Cheque>(_context);
        public IGenericRepository<BankReconciliation> BankReconciliations => _bankReconciliations ??= new GenericRepository<BankReconciliation>(_context);
        private IPartyRepository? _parties;
        private IOpenItemRepository? _openItems;
        private IGenericRepository<Allocation>? _allocations;
        public IPartyRepository Parties => _parties ??= new PartyRepository(_context);
        public IOpenItemRepository OpenItems => _openItems ??= new OpenItemRepository(_context);
        public IGenericRepository<Allocation> Allocations => _allocations ??= new GenericRepository<Allocation>(_context);
        private ILedgerRepository? _ledgerEntries;
        private IGenericRepository<ApprovalRecord>? _approvalRecords;
        public IGenericRepository<VoucherSequence> VoucherSequences => _voucherSequences ??= new GenericRepository<VoucherSequence>(_context);
        public ILedgerRepository LedgerEntries => _ledgerEntries ??= new LedgerRepository(_context);
        public IGenericRepository<ApprovalRecord> ApprovalRecords => _approvalRecords ??= new GenericRepository<ApprovalRecord>(_context);
        public IVoucherRepository Vouchers => _vouchers ??= new VoucherRepository(_context);
        public IAccountRepository Accounts => _accounts ??= new AccountRepository(_context);
        public IFiscalYearRepository FiscalYears => _fiscalYears ??= new FiscalYearRepository(_context);
        public IFiscalPeriodRepository FiscalPeriods => _fiscalPeriods ??= new FiscalPeriodRepository(_context);
        public IGenericRepository<AuditLog> AuditLogs => _auditLogs ??= new GenericRepository<AuditLog>(_context);
        public UnitOfWork(AppDbContext context)
        {
            _context = context;
            Designations = new DesignationRepository(context);
            Departments = new DepartmentRepository(context);
            Employees = new EmployeeRepository(context);
            Companies = new CompanyRepository(context);
            ProjectItems = new ProjectItemRepository(context);
            ProjectTasks = new ProjectTaskRepository(context);
            TaskRevisions = new TaskRevisionRepository(context);
            MotherCompanys = new MotherCompanyRepository(context);
            CrmCompanies = new CrmCompanyRepository(context);
            CrmContacts = new CrmContactRepository(context);
            Domains = new DomainRepository(context);
        }
        public ILeavePolicyRepository LeavePolicies => _leavePolicies ??= new LeavePolicyRepository(_context);
        public ILeaveEntitlementRepository LeaveEntitlements => _leaveEntitlements ??= new LeaveEntitlementRepository(_context);
        public ILeaveApplicationRepository LeaveApplications => _leaveApplications ??= new LeaveApplicationRepository(_context);
        public IHolidayRepository Holidays => _holidays ??= new HolidayRepository(_context);
        public IGenericRepository<CompensationGrant> CompensationGrants => _compensationGrants ??= new GenericRepository<CompensationGrant>(_context);
        public Task<int> SaveChangesAsync()
        {
            return _context.SaveChangesAsync();
        }

        public async Task BeginTransactionAsync()
        {
            _transaction = await _context.Database.BeginTransactionAsync();
        }

        public async Task CommitTransactionAsync()
        {
            try
            {
                await _context.SaveChangesAsync();
                if (_transaction != null)
                {
                    await _transaction.CommitAsync();
                }
            }
            catch
            {

                await RollbackTransactionAsync();
                throw;
            }
            finally
            {
                if (_transaction != null)
                {
                    await _transaction.DisposeAsync();
                    _transaction = null;
                }
            }
        }

        public async Task RollbackTransactionAsync()
        {
            if (_transaction != null)
            {
                await _transaction.RollbackAsync();
                await _transaction.DisposeAsync();
                _transaction = null;
            }
        }
        /// <summary>
        /// Preferred entry point for any multi-repository or cross-module write.
        /// Uses EF Core's execution strategy so this remains correct even if
        /// EnableRetryOnFailure() is later turned on for SqlServer — a raw
        /// BeginTransaction() call would throw under a retrying strategy.
        /// </summary>
        public async Task<TResult> ExecuteInTransactionAsync<TResult>(Func<Task<TResult>> operation)
        {
            var strategy = _context.Database.CreateExecutionStrategy();

            return await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await _context.Database.BeginTransactionAsync();
                try
                {
                    var result = await operation();
                    await _context.SaveChangesAsync();
                    await transaction.CommitAsync();
                    return result;
                }
                catch
                {
                    await transaction.RollbackAsync();
                    throw;
                }
            });
        }

        public async Task ExecuteInTransactionAsync(Func<Task> operation)
        {
            await ExecuteInTransactionAsync(async () =>
            {
                await operation();
                return true; // discarded — this overload just needs the transaction wrapper
            });
        }

        public void Dispose()
        {
            _transaction?.Dispose();
        }
    }
}
