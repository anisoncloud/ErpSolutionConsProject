using System.Security.Claims;
using Erp.Infrastructure.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Services
{
    public static class ActorExtensions
    {
        /// <summary>The signed-in user, for the security log and the self-protection rules of user administration.</summary>
        public static ActorInfo Actor(this ControllerBase controller)
        {
            var user = controller.User;
            Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id);
            return new ActorInfo(id, user.Identity?.Name ?? "?", controller.HttpContext.Connection.RemoteIpAddress?.ToString());
        }
    }
}
