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
        public List<FiscalPeriodDto> Periods { get; set; } = new();
    }
}
