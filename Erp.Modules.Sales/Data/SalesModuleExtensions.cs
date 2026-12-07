using Erp.Modules.Sales.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Sales.Data
{
    public static class SalesModuleExtensions
    {
        public static void ApplySalesModule(this ModelBuilder builder)
            => builder.ApplyConfigurationsFromAssembly(typeof(SalesModuleExtensions).Assembly);

        /// <summary>One authorization policy per permission. Repositories come from UnitOfWork; services are registered in Program.cs.</summary>
        public static IServiceCollection AddSalesModule(this IServiceCollection services)
        {
            services.AddAuthorization(options =>
            {
                foreach (var permission in SalesPermissions.All)
                    options.AddPolicy(permission, policy => policy.RequireClaim(SalesPermissions.ClaimType, permission));
            });
            return services;
        }
    }
}
