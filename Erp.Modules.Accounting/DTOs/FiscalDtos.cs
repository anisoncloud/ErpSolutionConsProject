using Erp.Modules.Accounting.Enums;

namespace Erp.Modules.Accounting.DTOs
{
    public class FiscalPeriodDto
    {
        public int Id { get; set; }
        public int PeriodNumber { get; set; }
        public string Name { get; set; } = string.Empty;
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public PeriodStatus Status { get; set; }
        public string? StatusChangedBy { get; set; }
        public DateTime? StatusChangedAt { get; set; }
        public string? StatusReason { get; set; }
    }

    public class FiscalYearDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public bool IsClosed { get; set; }
        public DateTime? ClosedAt { get; set; }
        public string? ClosedBy { get; set; }
        public int? ClosingVoucherId { get; set; }
        public List<FiscalPeriodDto> Periods { get; set; } = new();
    }

    public class ClosingLineDto
    {
        public string AccountCode { get; set; } = string.Empty;
        public string AccountName { get; set; } = string.Empty;
        public decimal Debit { get; set; }
        public decimal Credit { get; set; }
    }

    /// <summary>What closing a fiscal year would post, shown before the user confirms.</summary>
    public class ClosingPreviewDto
    {
        public int FiscalYearId { get; set; }
        public string FiscalYearName { get; set; } = string.Empty;
        public DateTime ClosingDate { get; set; }
        public int? RetainedEarningsAccountId { get; set; }
        public string? RetainedEarningsName { get; set; }
        public List<ClosingLineDto> Lines { get; set; } = new();
        public decimal TotalIncome { get; set; }
        public decimal TotalExpense { get; set; }
        public decimal NetProfit => TotalIncome - TotalExpense;
        public List<string> Errors { get; set; } = new();
        public List<AccountNodeDto> EquityAccounts { get; set; } = new();
        public bool CanClose => Errors.Count == 0 && Lines.Count > 0;
    }
}
