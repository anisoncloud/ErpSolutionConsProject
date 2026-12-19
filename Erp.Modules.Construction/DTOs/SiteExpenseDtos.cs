using Erp.Core.Contracts.Accounting;
using Erp.Core.Contracts.Construction;
using Erp.Modules.Construction.Enums;

namespace Erp.Modules.Construction.DTOs
{
    public class ExpenseHeadDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string AccountCode { get; set; } = string.Empty;
        /// <summary>Read side: the account's name in Accounting.</summary>
        public string? AccountName { get; set; }
        public string? Description { get; set; }
        public bool IsActive { get; set; } = true;
    }

    public class SiteExpenseListItemDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public DateTime ExpenseDate { get; set; }
        public int ProjectId { get; set; }
        public string ProjectLabel { get; set; } = string.Empty;
        /// <summary>The heads on the expense, e.g. "Labour payment, Tea and snacks".</summary>
        public string Heads { get; set; } = string.Empty;
        public decimal Total { get; set; }
        public SiteExpenseStatus Status { get; set; }
    }

    public class SiteExpenseEditDto
    {
        public int Id { get; set; }
        public string? Number { get; set; }
        public DateTime ExpenseDate { get; set; } = DateTime.Today;
        public int ProjectId { get; set; }
        public string PaymentAccountCode { get; set; } = string.Empty;
        public string? Notes { get; set; }
        public List<SiteExpenseLineEditDto> Lines { get; set; } = new();
    }

    public class SiteExpenseLineEditDto
    {
        public int ExpenseHeadId { get; set; }
        public string? PaidTo { get; set; }
        public string? Description { get; set; }
        public decimal? Quantity { get; set; }
        public string? Unit { get; set; }
        public decimal Amount { get; set; }
        // read side
        public string? HeadName { get; set; }
    }

    public class SiteExpenseDetailsDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public DateTime ExpenseDate { get; set; }
        public int ProjectId { get; set; }
        public string ProjectLabel { get; set; } = string.Empty;
        public string PaymentAccountCode { get; set; } = string.Empty;
        public string? PaymentAccountName { get; set; }
        public string? Notes { get; set; }
        public SiteExpenseStatus Status { get; set; }
        public decimal Total { get; set; }
        public string? CreatedBy { get; set; }
        public string? PostedBy { get; set; }
        public DateTime? PostedAt { get; set; }
        public string? CancelReason { get; set; }
        public string? ReversalReason { get; set; }
        public List<SiteExpenseLineEditDto> Lines { get; set; } = new();
        /// <summary>The Accounting journal of a posted expense, when one exists.</summary>
        public int? VoucherId { get; set; }
        public string? VoucherNo { get; set; }
        public string? VoucherStatus { get; set; }
        /// <summary>Accounting is connected (vouchers can be sent and looked up).</summary>
        public bool AccountingConnected { get; set; }
    }

    public class SiteExpenseFormOptions
    {
        public IReadOnlyList<ProjectLookupDto> Projects { get; set; } = Array.Empty<ProjectLookupDto>();
        public List<ExpenseHeadDto> Heads { get; set; } = new();
        public IReadOnlyList<PostingAccountDto> CashAccounts { get; set; } = Array.Empty<PostingAccountDto>();
    }
}
