using Erp.Modules.Construction.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Construction.Data
{
    public static class ConstructionModuleExtensions
    {
        public static void ApplyConstructionModule(this ModelBuilder builder)
            => builder.ApplyConfigurationsFromAssembly(typeof(ConstructionModuleExtensions).Assembly);

        /// <summary>One authorization policy per permission. Repositories come from UnitOfWork; services are registered in Program.cs.</summary>
        public static IServiceCollection AddConstructionModule(this IServiceCollection services)
        {
            services.AddAuthorization(options =>
            {
                foreach (var permission in ConstructionPermissions.All)
                    options.AddPolicy(permission, policy => policy.RequireClaim(ConstructionPermissions.ClaimType, permission));
            });
            return services;
        }
    }
}
