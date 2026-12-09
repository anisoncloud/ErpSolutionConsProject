using System.Security.Claims;
using Erp.Core.Identity;
using Erp.Infrastructure.Data;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Infrastructure.Seed
{
    public static class PurchaseInventorySeeder
    {
        /// <summary>Idempotent: grants permissions to roles, and seeds common units, one root category and one warehouse when there are none.</summary>
        public static async Task SeedAsync(IServiceProvider services)
        {
            var roles = services.GetRequiredService<RoleManager<ApplicationRole>>();
            var db = services.GetRequiredService<AppDbContext>();

            await GrantAsync(roles, "Admin", PurchaseInventoryPermissions.AdminDefaults);

            if (!await db.Set<UnitOfMeasure>().AnyAsync())
            {
                var units = new[] { ("PCS", "Piece"), ("KG", "Kilogram"), ("LTR", "Litre"), ("M", "Metre"), ("BOX", "Box"), ("PACK", "Pack"), ("SET", "Set"), ("DOZ", "Dozen") };
                db.Set<UnitOfMeasure>().AddRange(units.Select(u => new UnitOfMeasure { Code = u.Item1, Name = u.Item2, CreatedBy = "seed" }));
            }
            if (!await db.Set<ProductCategory>().AnyAsync())
                db.Set<ProductCategory>().Add(new ProductCategory { Code = "GENERAL", Name = "General", CreatedBy = "seed" });
            if (!await db.Set<Warehouse>().AnyAsync())
                db.Set<Warehouse>().Add(new Warehouse { Code = "MAIN", Name = "Main warehouse", CreatedBy = "seed" });
            await db.SaveChangesAsync();
        }

        private static async Task GrantAsync(RoleManager<ApplicationRole> roles, string roleName, IEnumerable<string> permissions)
        {
            var role = await roles.FindByNameAsync(roleName);
            if (role is null) return;
            var existing = (await roles.GetClaimsAsync(role))
                .Where(c => c.Type == PurchaseInventoryPermissions.ClaimType).Select(c => c.Value).ToHashSet();
            foreach (var p in permissions.Where(p => !existing.Contains(p)))
                await roles.AddClaimAsync(role, new Claim(PurchaseInventoryPermissions.ClaimType, p));
        }
    }
}
