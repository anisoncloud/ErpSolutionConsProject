using Erp.Modules.Accounting.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Accounting.Data
{
    public static class AccountingModuleExtensions
    {
        /// <summary>Accounting owns its EF configuration; AppDbContext calls this one line.</summary>
        public static void ApplyAccountingModule(this ModelBuilder builder)
        {
            builder.ApplyConfigurationsFromAssembly(typeof(AccountingModuleExtensions).Assembly);
        }

        /// <summary>
        /// Registers Accounting services and one authorization policy per permission.
        /// Repositories are created by UnitOfWork, so they are not registered here.
        /// </summary>
        public static IServiceCollection AddAccountingModule(this IServiceCollection services)
        {
            services.AddAuthorization(options =>
            {
                foreach (var permission in AccountingPermissions.All)
                {
                    options.AddPolicy(permission, policy =>
                        policy.RequireClaim(AccountingPermissions.ClaimType, permission));
                }
            });
            return services;
        }
    }
}
