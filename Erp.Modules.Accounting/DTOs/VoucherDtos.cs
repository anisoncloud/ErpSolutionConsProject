using Erp.Modules.Accounting.Enums;

namespace Erp.Modules.Accounting.DTOs
{
    public class VoucherLineDto
    {
        public int AccountId { get; set; }
        public decimal Debit { get; set; }
        public decimal Credit { get; set; }
        public string? Narration { get; set; }
        public string? CostCenter { get; set; }
        /// <summary>Receipt, payment and contra forms: the single amount of a counter line.</summary>
        public decimal Amount { get; set; }
        // read side only
        public int LineNo { get; set; }
        public string? AccountCode { get; set; }
        public string? AccountName { get; set; }
    }

    /// <summary>Input for creating (Id == 0) or updating a draft voucher.</summary>
    public class VoucherSaveDto
    {
        public int Id { get; set; }
        public VoucherType VoucherType { get; set; } = VoucherType.Journal;
        public DateTime VoucherDate { get; set; } = DateTime.Today;
        public string? Reference { get; set; }
        public string? Narration { get; set; }
        public string CurrencyCode { get; set; } = "BDT";
        public decimal ExchangeRate { get; set; } = 1m;
        /// <summary>Receipt, payment and contra only: the cash/bank account (for a contra, the account money leaves).</summary>
        public int CashAccountId { get; set; }
        public List<VoucherLineDto> Lines { get; set; } = new();
    }

    public class VoucherDetailDto : VoucherSaveDto
    {
        public string? VoucherNo { get; set; }
        public VoucherStatus Status { get; set; }
        public bool IsEditable { get; set; }
        public string? CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
        public decimal TotalDebit { get; set; }
        public decimal TotalCredit { get; set; }
        public decimal Difference => TotalDebit - TotalCredit;
        public string? SubmittedBy { get; set; }
        public string? ApprovedBy { get; set; }
        public string? PostedBy { get; set; }
        public DateTime? PostedAt { get; set; }
        public string? RejectionReason { get; set; }
        public int? ReversesVoucherId { get; set; }
        public int? ReversedByVoucherId { get; set; }
        public List<ApprovalRecordDto> History { get; set; } = new();
    }

    public class ApprovalRecordDto
    {
        public string Action { get; set; } = string.Empty;
        public string? ActedBy { get; set; }
        public DateTime ActedAt { get; set; }
        public string? Comment { get; set; }
    }

    /// <summary>What posting would do, without doing it.</summary>
    public class VoucherPreviewDto
    {
        public int VoucherId { get; set; }
        public string? NextVoucherNo { get; set; }
        public string? PeriodName { get; set; }
        public List<string> Errors { get; set; } = new();
        public bool CanPost => Errors.Count == 0;
        public List<VoucherLineDto> Entries { get; set; } = new();
        public decimal TotalDebit { get; set; }
        public decimal TotalCredit { get; set; }
    }

    public class VoucherListItemDto
    {
        public int Id { get; set; }
        public VoucherType VoucherType { get; set; }
        public string? VoucherNo { get; set; }
        public DateTime VoucherDate { get; set; }
        public string? Reference { get; set; }
        public string? Narration { get; set; }
        public VoucherStatus Status { get; set; }
        public string? CreatedBy { get; set; }
        public decimal TotalDebit { get; set; }
    }

    public class VoucherSearchDto
    {
        public VoucherType? VoucherType { get; set; }
        public VoucherStatus? Status { get; set; }
        public DateTime? From { get; set; }
        public DateTime? To { get; set; }
        public string? Text { get; set; }
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 25;
    }

    public class VoucherListDto
    {
        public List<VoucherListItemDto> Items { get; set; } = new();
        public int Total { get; set; }
        public VoucherSearchDto Criteria { get; set; } = new();
        public int TotalPages => Criteria.PageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(Total / (double)Criteria.PageSize));
    }
}
