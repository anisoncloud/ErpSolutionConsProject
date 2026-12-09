using Erp.Modules.Sales.Security;
using Erp.Modules.Sales.Services;

namespace Erp.Web.Services
{
    /// <summary>The current HTTP user as seen by Sales and POS.</summary>
    public class WebSalesUserContext : ISalesUserContext
    {
        private readonly IHttpContextAccessor _http;
        public WebSalesUserContext(IHttpContextAccessor http) => _http = http;

        public string? UserName => _http.HttpContext?.User?.Identity?.Name;
        public bool HasPermission(string permission) =>
            _http.HttpContext?.User?.HasClaim(SalesPermissions.ClaimType, permission) ?? false;
    }
}
