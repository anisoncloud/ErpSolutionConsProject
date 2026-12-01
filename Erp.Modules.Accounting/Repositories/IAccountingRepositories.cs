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

namespace Erp.Modules.Accounting.Repositories
{
    public interface IAuditLogRepository : IGenericRepository<AuditLog>
    {
        Task<(List<AuditLog> Items, int Total)> SearchAsync(int? companyId, DTOs.AuditSearchDto criteria, int skip, int take);
        Task<List<string>> DistinctAsync(int? companyId, bool entityNames);
    }

    public interface IPartyRepository : IGenericRepository<Party>
    {
        /// <summary>Tracked, non-deleted parties with their control account, ordered by code.</summary>
        Task<List<Party>> ListAsync(int? companyId, Enums.PartyKind? kind = null);
        Task<Party?> GetAsync(int id, int? companyId);
        Task<bool> CodeExistsAsync(int? companyId, Enums.PartyKind kind, string code, int? excludeId = null);
    }

    public interface IOpenItemRepository : IGenericRepository<OpenItem>
    {
        Task<OpenItem?> GetAsync(int id, int? companyId);
        /// <summary>Tracked items with their party, oldest first.</summary>
        Task<List<OpenItem>> ListAsync(int? companyId, Enums.PartyKind? kind = null, int? partyId = null, bool onlyOutstanding = false);
        Task<OpenItem?> GetByVoucherAsync(int voucherId);
    }

    public interface ILedgerRepository : IGenericRepository<LedgerEntry>
    {
        /// <summary>Debit/credit sums per account: before <paramref name="from"/> (opening) and from..to (period). Optionally one account only.</summary>
        Task<List<DTOs.AccountTotals>> GetTotalsAsync(int? companyId, DateTime from, DateTime to, int? accountId = null, bool excludeClosing = false);
        /// <summary>Posted entries in the range, oldest first, at most <paramref name="take"/> + 1 rows so callers can detect truncation.</summary>
        /// <summary>Every ledger entry of one account (typically a bank ledger) with its voucher reference, oldest first.</summary>
        Task<List<DTOs.BankLedgerItemDto>> GetBankItemsAsync(int? companyId, int accountId);
        Task<List<DTOs.LedgerEntryDto>> GetEntriesAsync(int? companyId, DateTime from, DateTime to, int? accountId, int take);
    }

    public interface IVoucherRepository : IGenericRepository<Voucher>
    {
        /// <summary>Tracked voucher with its lines (and each line's account), not soft-deleted.</summary>
        Task<Voucher?> GetWithLinesAsync(int id, int? companyId);
        Task<(List<DTOs.VoucherListItemDto> Items, int Total)> SearchAsync(int? companyId, DTOs.VoucherSearchDto criteria);
        /// <summary>Tax lines of posted vouchers in the range. Vouchers that were reversed, and the reversals themselves, are left out (they cancel).</summary>
        Task<Voucher?> FindBySourceAsync(int? companyId, string sourceModule, string sourceKey);
        Task<List<DTOs.TaxLineRow>> GetTaxLinesAsync(int? companyId, DateTime from, DateTime to);
    }
}
