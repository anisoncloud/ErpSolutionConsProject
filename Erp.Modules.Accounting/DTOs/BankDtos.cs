using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;

namespace Erp.Modules.Accounting.DTOs
{
    public class BankAccountDto
    {
        public int Id { get; set; }
        public int AccountId { get; set; }
        public string? LedgerName { get; set; }
        public string BankName { get; set; } = string.Empty;
        public string? Branch { get; set; }
        public string AccountNumber { get; set; } = string.Empty;
        public string CurrencyCode { get; set; } = "BDT";
        public bool IsActive { get; set; } = true;
        public int UnmatchedLines { get; set; }
        public DateTime? LastReconciledTo { get; set; }
    }

    public class BankStatementDto
    {
        public int Id { get; set; }
        public int BankAccountId { get; set; }
        public string? FileName { get; set; }
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public decimal OpeningBalance { get; set; }
        public decimal ClosingBalance { get; set; }
        public int LineCount { get; set; }
        public int UnmatchedCount { get; set; }
        public bool IsReconciled { get; set; }
    }

    public class ImportStatementDto
    {
        public int BankAccountId { get; set; }
        public string? FileName { get; set; }
        public string Content { get; set; } = string.Empty;
        /// <summary>Needed when the file has no usable running-balance column.</summary>
        public decimal? OpeningBalance { get; set; }
        public decimal? ClosingBalance { get; set; }
    }

    public class BankLineDto
    {
        public int Id { get; set; }
        public int StatementId { get; set; }
        public DateTime Date { get; set; }
        public string? Description { get; set; }
        public string? Reference { get; set; }
        public decimal Amount { get; set; }
        public int? AdjustmentVoucherId { get; set; }
        public Guid? GroupId { get; set; }
    }

    public class BankLedgerItemDto
    {
        public int Id { get; set; }
        public DateTime Date { get; set; }
        public int VoucherId { get; set; }
        public string VoucherNo { get; set; } = string.Empty;
        public string? Reference { get; set; }
        public string? Narration { get; set; }
        /// <summary>Debit minus credit: money in is positive.</summary>
        public decimal Net { get; set; }
        public Guid? GroupId { get; set; }
    }

    public class MatchGroupDto
    {
        public Guid GroupId { get; set; }
        public bool IsAuto { get; set; }
        public bool IsLocked { get; set; }
        public List<BankLineDto> Lines { get; set; } = new();
        public List<BankLedgerItemDto> Entries { get; set; } = new();
    }

    public class WorkbenchDto
    {
        public BankAccountDto Bank { get; set; } = new();
        public BankStatementDto Statement { get; set; } = new();
        public List<BankLineDto> UnmatchedLines { get; set; } = new();
        public List<BankLedgerItemDto> UnmatchedEntries { get; set; } = new();
        public List<MatchGroupDto> Matches { get; set; } = new();
    }

    public class ChequeDto
    {
        public int Id { get; set; }
        public int BankAccountId { get; set; }
        public string? BankName { get; set; }
        public ChequeDirection Direction { get; set; } = ChequeDirection.Issued;
        public string ChequeNo { get; set; } = string.Empty;
        public DateTime ChequeDate { get; set; } = DateTime.Today;
        public decimal Amount { get; set; }
        public string? Party { get; set; }
        public int? VoucherId { get; set; }
        public ChequeStatus Status { get; set; }
        public DateTime? StatusDate { get; set; }
        public string? Notes { get; set; }
        public bool IsPostDated { get; set; }
    }

    public class ReconciliationDto
    {
        public BankAccountDto Bank { get; set; } = new();
        public BankStatementDto Statement { get; set; } = new();
        public ReconciliationFigures Figures { get; set; } = new(0, 0, 0, 0, 0, 0);
        public List<BankLedgerItemDto> DepositsInTransit { get; set; } = new();
        public List<BankLedgerItemDto> OutstandingPayments { get; set; } = new();
        public List<BankLineDto> UnrecordedLines { get; set; } = new();
        public bool IsComplete { get; set; }
        public string? CompletedBy { get; set; }
        public DateTime? CompletedAt { get; set; }
    }
}
