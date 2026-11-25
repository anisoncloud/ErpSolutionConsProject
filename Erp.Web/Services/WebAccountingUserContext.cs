using System.Security.Claims;
using Erp.Modules.Accounting.Security;
using Erp.Modules.Accounting.Services;

namespace Erp.Web.Services
{
    /// <summary>The current HTTP user as seen by Accounting. Single default company for now (CompanyId = null).</summary>
    public class WebAccountingUserContext : IAccountingUserContext
    {
        private readonly IHttpContextAccessor _http;
        private readonly string _fallbackCorrelationId = Guid.NewGuid().ToString("N");

        public WebAccountingUserContext(IHttpContextAccessor http) => _http = http;

        private ClaimsPrincipal? Principal => _http.HttpContext?.User;

        public Guid? UserId =>
            Guid.TryParse(Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
        public string? UserName => Principal?.Identity?.Name;
        public int? CompanyId => null;
        public string? IpAddress => _http.HttpContext?.Connection.RemoteIpAddress?.ToString();
        public string CorrelationId => _http.HttpContext?.TraceIdentifier ?? _fallbackCorrelationId;
        public bool HasPermission(string permission) =>
            Principal?.HasClaim(AccountingPermissions.ClaimType, permission) ?? false;
    }
}
