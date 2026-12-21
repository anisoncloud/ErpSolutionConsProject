using Erp.Core.Contracts.Accounting;
using Erp.Core.Contracts.Construction;
using Erp.Modules.Construction.Enums;

namespace Erp.Modules.Construction.DTOs
{
    /// <summary>Posted figures. Balance = billed − paid: positive is owed to the contractor, negative an advance paid.</summary>
    public class ContractorFigures
    {
        public decimal Billed { get; set; }
        public decimal Paid { get; set; }
        public decimal Balance => Billed - Paid;
    }

    public class ContractorDto : ContractorFigures
    {
        public int Id { get; set; }
        public string? Code { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Trade { get; set; }
        public string? Phone { get; set; }
        public string? NationalId { get; set; }
        public string? Address { get; set; }
        public string? Notes { get; set; }
        public bool IsActive { get; set; } = true;
        public int OpenWorkOrders { get; set; }
    }

    public class WorkOrderDto : ContractorFigures
    {
        public int Id { get; set; }
        public string? Number { get; set; }
        public int ProjectId { get; set; }
        public int ContractorId { get; set; }
        public string Description { get; set; } = string.Empty;
        public string? WorkArea { get; set; }
        public decimal AgreedAmount { get; set; }
        public DateTime StartDate { get; set; } = DateTime.Today;
        public DateTime? EndDate { get; set; }
        public string? Notes { get; set; }
        // read side
        public WorkOrderStatus Status { get; set; } = WorkOrderStatus.Open;
        public string? ProjectLabel { get; set; }
        public string? ContractorName { get; set; }
        /// <summary>Agreed − billed, when an amount was agreed.</summary>
        public decimal? LeftToBill => AgreedAmount > 0 ? AgreedAmount - Billed : null;
        public bool OverAgreed => AgreedAmount > 0 && Billed > AgreedAmount;
    }

    public class ContractorTransactionDto
    {
        public int Id { get; set; }
        public ContractorTransactionKind Kind { get; set; }
        public string? Number { get; set; }
        public int WorkOrderId { get; set; }
        public DateTime TransactionDate { get; set; } = DateTime.Today;
        public decimal Amount { get; set; }
        public string? PaymentAccountCode { get; set; }
        public string? Reference { get; set; }
        public string? Notes { get; set; }
        // read side
        public ContractorTransactionStatus Status { get; set; }
        public string? WorkOrderNumber { get; set; }
        public string? WorkOrderDescription { get; set; }
        public int ProjectId { get; set; }
        public string? ProjectLabel { get; set; }
        public int ContractorId { get; set; }
        public string? ContractorName { get; set; }
        public string? PaymentAccountName { get; set; }
        public string? CreatedBy { get; set; }
        public string? PostedBy { get; set; }
        public DateTime? PostedAt { get; set; }
        public string? CancelReason { get; set; }
        public string? ReversalReason { get; set; }
        public int? VoucherId { get; set; }
        public string? VoucherNo { get; set; }
        public string? VoucherStatus { get; set; }
        public bool AccountingConnected { get; set; }
    }

    /// <summary>One line of a contractor's ledger: a posted bill (credit, raises the balance) or payment (debit).</summary>
    public class ContractorLedgerLine
    {
        public int TransactionId { get; set; }
        public DateTime Date { get; set; }
        public string Number { get; set; } = string.Empty;
        public ContractorTransactionKind Kind { get; set; }
        public string WorkOrderNumber { get; set; } = string.Empty;
        public string ProjectCode { get; set; } = string.Empty;
        public string? Reference { get; set; }
        public decimal Bill { get; set; }
        public decimal Payment { get; set; }
        public decimal Balance { get; set; }
    }

    public class ContractorStatementDto
    {
        public ContractorDto Contractor { get; set; } = new();
        public List<WorkOrderDto> WorkOrders { get; set; } = new();
        public List<ContractorLedgerLine> Ledger { get; set; } = new();
    }

    public class WorkOrderDetailsDto
    {
        public WorkOrderDto WorkOrder { get; set; } = new();
        public List<ContractorTransactionDto> Transactions { get; set; } = new();
    }

    public class WorkOrderFormOptions
    {
        public IReadOnlyList<ProjectLookupDto> Projects { get; set; } = Array.Empty<ProjectLookupDto>();
        public List<ContractorDto> Contractors { get; set; } = new();
    }

    public class ContractorTransactionFormOptions
    {
        public List<WorkOrderDto> WorkOrders { get; set; } = new();
        public IReadOnlyList<PostingAccountDto> CashAccounts { get; set; } = Array.Empty<PostingAccountDto>();
    }

    public class ConstructionSettingsDto
    {
        public string? ContractorCostAccount { get; set; }
        public string? ContractorPayableAccount { get; set; }
        public string? SalaryAccount { get; set; }
        public string? StaffAdvanceAccount { get; set; }
        // read side
        public IReadOnlyList<PostingAccountDto> Accounts { get; set; } = Array.Empty<PostingAccountDto>();
    }
}
