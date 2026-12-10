using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Erp.Web.Services
{
    /// <summary>
    /// A user given a temporary password (new login, reset, or the seeded admin) must choose their own before using the app.
    /// Only the account pages stay open. The POS API answers 403 instead.
    /// </summary>
    public class MustChangePasswordFilter : IAsyncActionFilter
    {
        public Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            var user = context.HttpContext.User;
            if (user.Identity?.IsAuthenticated == true && user.HasClaim(ErpClaimsPrincipalFactory.MustChangePasswordClaim, "true"))
            {
                var area = context.RouteData.Values["area"] as string;
                var controller = context.RouteData.Values["controller"] as string;
                var open = string.IsNullOrEmpty(area) && string.Equals(controller, "Account", StringComparison.OrdinalIgnoreCase);
                if (!open)
                {
                    context.Result = context.HttpContext.Request.Path.StartsWithSegments("/api")
                        ? new StatusCodeResult(StatusCodes.Status403Forbidden)
                        : new RedirectToActionResult("ChangePassword", "Account", new { area = "" });
                    return Task.CompletedTask;
                }
            }
            return next();
        }
    }
}
