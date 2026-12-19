using Erp.Modules.Construction.Security;
using Erp.Modules.Construction.Services;

namespace Erp.Web.Services
{
    /// <summary>The current HTTP user as seen by Construction.</summary>
    public class WebConstructionUserContext : IConstructionUserContext
    {
        private readonly IHttpContextAccessor _http;
        public WebConstructionUserContext(IHttpContextAccessor http) => _http = http;

        public string? UserName => _http.HttpContext?.User?.Identity?.Name;
        public bool HasPermission(string permission) =>
            _http.HttpContext?.User?.HasClaim(ConstructionPermissions.ClaimType, permission) ?? false;
    }
}
