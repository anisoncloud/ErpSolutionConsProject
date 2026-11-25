using Erp.Core;

namespace Erp.Modules.Accounting.Entities
{
    /// <summary>Append-only record of a business action. No update/delete paths exist in the services.</summary>
    public class AuditLog : BaseEntity
    {
        public DateTime At { get; set; } = DateTime.UtcNow;
        public int? CompanyId { get; set; }
        public Guid? UserId { get; set; }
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
}
