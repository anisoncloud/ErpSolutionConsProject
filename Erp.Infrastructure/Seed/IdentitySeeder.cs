using System.Security.Claims;
using Erp.Core.Identity;
using Erp.Infrastructure.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Infrastructure.Seed
{
    /// <summary>
    /// Runs at startup (Program.cs). Creates the standard roles and the first administrator.
    /// A standard role gets its permissions once: when it is created, or when it exists with no permission at all. After that it
    /// belongs to the administrators, so their changes survive a restart. Admin always holds PermissionCatalog.AdminDefaults.
    /// </summary>
    public class IdentitySeeder
    {
        public static async Task SeedAsync(IServiceProvider services)
        {
            var roleManager = services.GetRequiredService<RoleManager<ApplicationRole>>();
            var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();

            foreach (var standard in StandardRoles.All)
            {
                var role = await roleManager.FindByNameAsync(standard.Name);
                var created = role is null;
                if (role is null)
                {
                    role = new ApplicationRole { Name = standard.Name, Description = standard.Description };
                    await roleManager.CreateAsync(role);
                }
                var isAdmin = standard.Name == StandardRoles.Admin;
                if (isAdmin && !role.IsSystem || role.Description is null)
                {
                    role.IsSystem |= isAdmin;
                    role.Description ??= standard.Description;
                    await roleManager.UpdateAsync(role);
                }

                var held = (await roleManager.GetClaimsAsync(role))
                    .Where(c => c.Type == PermissionCatalog.ClaimType).Select(c => c.Value).ToHashSet(StringComparer.Ordinal);
                if (isAdmin || created || held.Count == 0)
                    foreach (var p in standard.Permissions.Where(p => !held.Contains(p)))
                        await roleManager.AddClaimAsync(role, new Claim(PermissionCatalog.ClaimType, p));
            }

            const string adminEmail = "admin@erp.com";
            if (await userManager.FindByEmailAsync(adminEmail) is null)
            {
                var adminUser = new ApplicationUser
                {
                    UserName = adminEmail,
                    Email = adminEmail,
                    FullName = "System Administrator",
                    EmailConfirmed = true,
                    CreatedAt = DateTime.UtcNow,
                    // The well-known first password must be replaced at the first sign-in.
                    MustChangePassword = true
                };
                var result = await userManager.CreateAsync(adminUser, "Admin@123");
                if (result.Succeeded)
                    await userManager.AddToRoleAsync(adminUser, StandardRoles.Admin);
            }
        }
    }
}
