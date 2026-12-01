using System.Text;
using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Repositories;
using Erp.Modules.Accounting.Security;

namespace Erp.Modules.Accounting.Services
{
    /// <summary>Read-only access to the audit trail. There is deliberately no way to change or delete a row from here.</summary>
    public interface IAuditQueryService
    {
        Task<AuditListDto> SearchAsync(AuditSearchDto criteria);
        Task<AuditRowDto?> GetAsync(int id);
        Task<string> ExportCsvAsync(AuditSearchDto criteria);
    }

    public class AuditQueryService : IAuditQueryService
    {
        public const int PageSize = 50;
        private const int ExportLimit = 20000;
        private readonly IAccountingUnitOfWork _uow;
        private readonly IAccountingUserContext _user;

        public AuditQueryService(IAccountingUnitOfWork uow, IAccountingUserContext user)
        {
            _uow = uow;
            _user = user;
        }

        public async Task<AuditListDto> SearchAsync(AuditSearchDto criteria)
        {
            _user.Require(AccountingPermissions.AuditView);
            criteria.Page = Math.Max(1, criteria.Page);
            var (items, total) = await _uow.AuditLogs.SearchAsync(_user.CompanyId, criteria, (criteria.Page - 1) * PageSize, PageSize);
            return new AuditListDto
            {
                Criteria = criteria, Total = total, PageSize = PageSize, Rows = items.Select(ToDto).ToList(),
                EntityNames = await _uow.AuditLogs.DistinctAsync(_user.CompanyId, true),
                Actions = await _uow.AuditLogs.DistinctAsync(_user.CompanyId, false)
            };
        }

        public async Task<AuditRowDto?> GetAsync(int id)
        {
            _user.Require(AccountingPermissions.AuditView);
            var row = (await _uow.AuditLogs.FindAsync(a => a.Id == id && a.CompanyId == _user.CompanyId)).FirstOrDefault();
            return row is null ? null : ToDto(row);
        }

        public async Task<string> ExportCsvAsync(AuditSearchDto criteria)
        {
            _user.Require(AccountingPermissions.AuditView);
            var (items, total) = await _uow.AuditLogs.SearchAsync(_user.CompanyId, criteria, 0, ExportLimit);
            var sb = new StringBuilder();
            sb.AppendLine("Time (UTC),User,IP,Action,Entity,Entity id,Reason,Correlation id,Before,After");
            foreach (var a in items)
                sb.AppendLine(string.Join(',', a.At.ToString("yyyy-MM-dd HH:mm:ss"), Cell(a.UserName), Cell(a.IpAddress), Cell(a.Action), Cell(a.EntityName),
                    Cell(a.EntityId), Cell(a.Reason), Cell(a.CorrelationId), Cell(a.BeforeJson), Cell(a.AfterJson)));
            if (total > ExportLimit) sb.AppendLine($"\"Export limited to the newest {ExportLimit} of {total} rows. Narrow the filters.\"");
            return sb.ToString();
        }

        private static string Cell(string? v)
        {
            if (string.IsNullOrEmpty(v)) return "";
            if ("=+-@\t\r".Contains(v[0])) v = "'" + v;   // stop spreadsheets from running a cell as a formula
            return "\"" + v.Replace("\"", "\"\"") + "\"";
        }

        private static AuditRowDto ToDto(AuditLog a) => new()
        {
            Id = a.Id, At = a.At, UserName = a.UserName, IpAddress = a.IpAddress, Action = a.Action, EntityName = a.EntityName, EntityId = a.EntityId,
            BeforeJson = a.BeforeJson, AfterJson = a.AfterJson, Reason = a.Reason, CorrelationId = a.CorrelationId
        };
    }
}
