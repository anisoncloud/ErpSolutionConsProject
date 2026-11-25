using System.Text.Json;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Repositories;

namespace Erp.Modules.Accounting.Services
{
    public interface IAuditService
    {
        /// <summary>Stages an audit row on the unit of work; it is saved in the same SaveChanges as the business change.</summary>
        Task LogAsync(string action, string entityName, object entityId, object? before = null, object? after = null, string? reason = null);
    }

    public class AuditService : IAuditService
    {
        private static readonly JsonSerializerOptions Json = new() { ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles };
        private readonly IAccountingUnitOfWork _uow;
        private readonly IAccountingUserContext _user;

        public AuditService(IAccountingUnitOfWork uow, IAccountingUserContext user)
        {
            _uow = uow;
            _user = user;
        }

        public Task<int> SaveAsync() => _uow.SaveChangesAsync();

        public async Task LogAsync(string action, string entityName, object entityId, object? before = null, object? after = null, string? reason = null)
        {
            await _uow.AuditLogs.AddAsync(new AuditLog
            {
                At = DateTime.UtcNow,
                CompanyId = _user.CompanyId,
                UserId = _user.UserId,
                UserName = _user.UserName,
                IpAddress = _user.IpAddress,
                Action = action,
                EntityName = entityName,
                EntityId = entityId.ToString() ?? string.Empty,
                BeforeJson = before is null ? null : JsonSerializer.Serialize(before, Json),
                AfterJson = after is null ? null : JsonSerializer.Serialize(after, Json),
                Reason = reason,
                CorrelationId = _user.CorrelationId,
                CreatedBy = _user.UserName
            });
        }
    }
}
