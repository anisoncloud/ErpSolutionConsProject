using Erp.Core.Contracts.Accounting;
using Erp.Core.Contracts.Construction;
using Erp.Core.Contracts.Hrm;
using Erp.Modules.Construction.Enums;

namespace Erp.Modules.Construction.DTOs
{
    public class SalarySheetListItemDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public int ProjectId { get; set; }
        public string ProjectLabel { get; set; } = string.Empty;
        public int Year { get; set; }
        public int Month { get; set; }
        public string Period => new DateTime(Year, Month, 1).ToString("MMMM yyyy");
        public DateTime PaymentDate { get; set; }
        public int People { get; set; }
        public decimal Gross { get; set; }
        public decimal Net { get; set; }
        public SalarySheetStatus Status { get; set; }
    }

    public class SalaryLineDto
    {
        public int? EmployeeId { get; set; }
        public string? Name { get; set; }
        public string? Designation { get; set; }
        public decimal Gross { get; set; }
        public decimal AdvanceDeduction { get; set; }
        public decimal OtherDeduction { get; set; }
        public string? Remarks { get; set; }
        // read side
        public decimal Net { get; set; }
        /// <summary>Advance still owed by this person (posted advances − posted deductions).</summary>
        public decimal AdvanceOutstanding { get; set; }
        /// <summary>Sheet details: advances the person took in the sheet's month (posted).</summary>
        public decimal AdvanceTakenInMonth { get; set; }
        /// <summary>Sheet details: advance owed before this sheet's cut (posted advances up to the payment date, less earlier sheets' cuts).</summary>
        public decimal AdvanceOwedBefore { get; set; }
        /// <summary>Advance still due after this sheet's cut.</summary>
        public decimal AdvanceDueAfter => AdvanceOwedBefore - AdvanceDeduction;
        /// <summary>New sheets: the person was added because they owe an advance on the project (not on the previous sheet).</summary>
        public bool AddedForAdvance { get; set; }
    }

    public class SalarySheetEditDto
    {
        public int Id { get; set; }
        public string? Number { get; set; }
        public int ProjectId { get; set; }
        public int Year { get; set; } = DateTime.Today.Year;
        public int Month { get; set; } = DateTime.Today.Month;
        public DateTime PaymentDate { get; set; } = DateTime.Today;
        public string PaymentAccountCode { get; set; } = string.Empty;
        public string? Notes { get; set; }
        public List<SalaryLineDto> Lines { get; set; } = new();
        /// <summary>Read side, new sheets: the sheet the people and salaries were copied from.</summary>
        public string? CopiedFrom { get; set; }
    }

    public class SalarySheetDetailsDto : SalarySheetEditDto
    {
        public string ProjectLabel { get; set; } = string.Empty;
        public string Period => new DateTime(Year, Month, 1).ToString("MMMM yyyy");
        public SalarySheetStatus Status { get; set; }
        public string? PaymentAccountName { get; set; }
        public decimal Gross { get; set; }
        public decimal AdvanceDeducted { get; set; }
        public decimal OtherDeducted { get; set; }
        public decimal Net { get; set; }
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

    public class StaffAdvanceDto
    {
        public int Id { get; set; }
        public string? Number { get; set; }
        public int ProjectId { get; set; }
        public int? EmployeeId { get; set; }
        public string? Name { get; set; }
        public DateTime AdvanceDate { get; set; } = DateTime.Today;
        public decimal Amount { get; set; }
        public string PaymentAccountCode { get; set; } = string.Empty;
        public string? Reason { get; set; }
        // read side
        public string? ProjectLabel { get; set; }
        public SalarySheetStatus Status { get; set; }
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

    /// <summary>What a person has had as advances and what was deducted from salary (posted only).</summary>
    public class AdvanceBalanceDto
    {
        public int? EmployeeId { get; set; }
        public string Name { get; set; } = string.Empty;
        public decimal Given { get; set; }
        public decimal Deducted { get; set; }
        public decimal Outstanding => Given - Deducted;
    }

    public class SalaryFormOptions
    {
        public IReadOnlyList<ProjectLookupDto> Projects { get; set; } = Array.Empty<ProjectLookupDto>();
        public IReadOnlyList<EmployeeLookupDto> Employees { get; set; } = Array.Empty<EmployeeLookupDto>();
        public IReadOnlyList<PostingAccountDto> CashAccounts { get; set; } = Array.Empty<PostingAccountDto>();
    }
}
