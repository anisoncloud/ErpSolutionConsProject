using System.Security.Claims;
using Erp.Core.Identity;
using Erp.Modules.Sales.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Infrastructure.Seed
{
    public static class SalesSeeder
    {
        /// <summary>Idempotent: grants the Sales and POS permissions to Admin (all but self-approval). The walk-in customer comes with the customer directory (slice 2).</summary>
        public static async Task SeedAsync(IServiceProvider services)
        {
            var roles = services.GetRequiredService<RoleManager<ApplicationRole>>();
            var role = await roles.FindByNameAsync("Admin");
            if (role is null) return;
            var existing = (await roles.GetClaimsAsync(role))
                .Where(c => c.Type == SalesPermissions.ClaimType).Select(c => c.Value).ToHashSet();
            foreach (var p in SalesPermissions.AdminDefaults.Where(p => !existing.Contains(p)))
                await roles.AddClaimAsync(role, new Claim(SalesPermissions.ClaimType, p));
        }
    }
}
