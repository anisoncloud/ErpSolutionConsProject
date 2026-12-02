using Erp.Modules.PurchaseInventory.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.PurchaseInventory.Data
{
    public static class PurchaseInventoryModuleExtensions
    {
        public static void ApplyPurchaseInventoryModule(this ModelBuilder builder)
            => builder.ApplyConfigurationsFromAssembly(typeof(PurchaseInventoryModuleExtensions).Assembly);

        /// <summary>One authorization policy per permission. Repositories come from UnitOfWork; services are registered in Program.cs.</summary>
        public static IServiceCollection AddPurchaseInventoryModule(this IServiceCollection services)
        {
            services.AddAuthorization(options =>
            {
                foreach (var permission in PurchaseInventoryPermissions.All)
                    options.AddPolicy(permission, policy => policy.RequireClaim(PurchaseInventoryPermissions.ClaimType, permission));
            });
            return services;
        }
    }
}
