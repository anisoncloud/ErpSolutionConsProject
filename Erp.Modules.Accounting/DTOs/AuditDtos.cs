namespace Erp.Modules.Accounting.DTOs
{
    public class AuditSearchDto
    {
        public DateTime? From { get; set; }
        public DateTime? To { get; set; }
        public string? User { get; set; }
        public string? EntityName { get; set; }
        public string? Action { get; set; }
        public string? EntityId { get; set; }
        public int Page { get; set; } = 1;
    }

    public class AuditRowDto
    {
        public int Id { get; set; }
        public DateTime At { get; set; }
        public string? UserName { get; set; }
        public string? IpAddress { get; set; }
        public string Action { get; set; } = string.Empty;
        public string EntityName { get; set; } = string.Empty;
        public string EntityId { get; set; } = string.Empty;
        public string? BeforeJson { get; set; }
        public string? AfterJson { get; set; }
        public string? Reason { get; set; }
        public string? CorrelationId { get; set; }
    }

    public class AuditListDto
    {
        public AuditSearchDto Criteria { get; set; } = new();
        public List<AuditRowDto> Rows { get; set; } = new();
        public int Total { get; set; }
        public int PageSize { get; set; }
        public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)Math.Max(1, PageSize)));
        public List<string> EntityNames { get; set; } = new();
        public List<string> Actions { get; set; } = new();
    }
}
