using System.Security.Claims;
using Erp.Core.Identity;
using Erp.Infrastructure.Data;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Infrastructure.Seed
{
    public static class SalesSeeder
    {
        /// <summary>Idempotent: adds the walk-in customer when there is none, and grants the Sales and POS permissions to Admin (all but self-approval).</summary>
        public static async Task SeedAsync(IServiceProvider services)
        {
            var db = services.GetRequiredService<AppDbContext>();
            if (!await db.Set<Customer>().AnyAsync(c => c.IsWalkIn && !c.IsDeleted))
            {
                db.Set<Customer>().Add(Customer.CreateWalkIn("seed"));
                await db.SaveChangesAsync();
            }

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
