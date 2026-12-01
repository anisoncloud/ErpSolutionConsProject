namespace Erp.Core.Contracts.Accounting
{
    // ---------------------------------------------------------------------------------------------
    // Events: other modules react to accounting facts by registering an IAccountingEventHandler<T>.
    // Handlers run in-process after the accounting transaction has committed. A failing handler is
    // logged and never undoes the posting, so handlers must be idempotent and able to retry.
    // ---------------------------------------------------------------------------------------------

    public interface IAccountingEvent
    {
        DateTime OccurredAt { get; }
    }

    public interface IAccountingEventHandler<in TEvent> where TEvent : IAccountingEvent
    {
        Task HandleAsync(TEvent accountingEvent, CancellationToken cancellationToken = default);
    }

    /// <summary>A voucher was posted to the ledger.</summary>
    public record VoucherPosted(int VoucherId, string VoucherNo, string VoucherType, DateTime VoucherDate, decimal TotalAmount,
        int? CompanyId, string? SourceModule, string? SourceKey, string? PostedBy, DateTime OccurredAt) : IAccountingEvent;

    /// <summary>A posted voucher was reversed by <see cref="ReversalVoucherId"/>.</summary>
    public record VoucherReversed(int VoucherId, string VoucherNo, int ReversalVoucherId, string ReversalVoucherNo, string Reason,
        int? CompanyId, string? SourceModule, string? SourceKey, string? ReversedBy, DateTime OccurredAt) : IAccountingEvent;

    /// <summary>A fiscal period was soft-closed or hard-locked.</summary>
    public record PeriodLocked(int PeriodId, string PeriodName, int FiscalYearId, string Status, string? ChangedBy, DateTime OccurredAt) : IAccountingEvent;

    /// <summary>A fiscal year was closed and its profit carried to retained earnings.</summary>
    public record FiscalYearClosed(int FiscalYearId, string FiscalYearName, int ClosingVoucherId, decimal NetProfit, string? ClosedBy, DateTime OccurredAt) : IAccountingEvent;

    // ---------------------------------------------------------------------------------------------
    // Posting into accounting from other modules.
    // ---------------------------------------------------------------------------------------------

    public record SystemVoucherLine(string AccountCode, decimal Debit, decimal Credit, string? Narration = null, string? CostCenter = null);

    /// <summary>
    /// A voucher proposed by another module (payroll, inventory, ...). <see cref="SourceModule"/> + <see cref="SourceKey"/> identify the
    /// business document it came from and make the call idempotent: sending the same pair again returns the voucher that already exists.
    /// </summary>
    public record SystemVoucherRequest(string SourceModule, string SourceKey, DateTime Date, string? Reference, string? Narration,
        IReadOnlyList<SystemVoucherLine> Lines);

    public record SystemVoucherResult(int VoucherId, bool AlreadyExisted, string Status, string? VoucherNo);

    public interface IAccountingIntegrationService
    {
        /// <summary>
        /// Creates a balanced Journal as a <b>draft</b>. It still goes through submit, approval, preview and posting like any other voucher;
        /// nothing from another module posts straight to the ledger.
        /// </summary>
        Task<SystemVoucherResult> CreateDraftVoucherAsync(SystemVoucherRequest request);

        Task<SystemVoucherResult?> FindAsync(string sourceModule, string sourceKey);
    }
}
