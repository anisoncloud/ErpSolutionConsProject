using Erp.Modules.PurchaseInventory.Security;
using Erp.Modules.PurchaseInventory.Services;

namespace Erp.Web.Services
{
    /// <summary>The current HTTP user as seen by Purchase &amp; Inventory.</summary>
    public class WebPurchaseInventoryUserContext : IPurchaseInventoryUserContext
    {
        private readonly IHttpContextAccessor _http;
        public WebPurchaseInventoryUserContext(IHttpContextAccessor http) => _http = http;

        public string? UserName => _http.HttpContext?.User?.Identity?.Name;
        public bool HasPermission(string permission) =>
            _http.HttpContext?.User?.HasClaim(PurchaseInventoryPermissions.ClaimType, permission) ?? false;
    }
}
