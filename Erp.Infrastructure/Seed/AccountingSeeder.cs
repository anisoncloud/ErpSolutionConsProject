using System.Security.Claims;
using Erp.Core.Identity;
using Erp.Infrastructure.Data;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Infrastructure.Seed
{
    public static class AccountingSeeder
    {
        /// <summary>Idempotent: grants permissions to roles and creates the five root accounts if the chart is empty.</summary>
        public static async Task SeedAsync(IServiceProvider services)
        {
            var roles = services.GetRequiredService<RoleManager<ApplicationRole>>();
            var db = services.GetRequiredService<AppDbContext>();

            // Admin gets everything; Accountant everything except period reopen and self-approval.
            await GrantAsync(roles, "Admin", AccountingPermissions.All);
            await GrantAsync(roles, "Accountant", AccountingPermissions.All.Where(p =>
                p != AccountingPermissions.PeriodReopen && p != AccountingPermissions.VoucherSelfApprove && p != AccountingPermissions.YearClose));

            if (!await db.Set<Account>().AnyAsync())
            {
                db.Set<Account>().AddRange(
                    Account.CreateRoot(null, "1", "Assets", AccountType.Asset),
                    Account.CreateRoot(null, "2", "Liabilities", AccountType.Liability),
                    Account.CreateRoot(null, "3", "Equity", AccountType.Equity),
                    Account.CreateRoot(null, "4", "Income", AccountType.Income),
                    Account.CreateRoot(null, "5", "Expenses", AccountType.Expense));
                await db.SaveChangesAsync();
            }
            await SeedTaxCodesAsync(db);
        }

        private static async Task SeedTaxCodesAsync(AppDbContext db)
        {
            if (await db.Set<TaxCode>().AnyAsync()) return;
            const string verify = "PLACEHOLDER: verify the rate and applicability with your accountant, then map the ledger account.";
            var from = new DateTime(2020, 1, 1);
            db.Set<TaxCode>().AddRange(
                TaxCode.Create(null, "VAT-STD", "Output VAT (standard)", TaxKind.OutputVat, 15m, from, null, null, TaxRounding.Nearest, verify, "seed"),
                TaxCode.Create(null, "VAT-ZERO", "Output VAT (zero-rated)", TaxKind.OutputVat, 0m, from, null, null, TaxRounding.Nearest, verify, "seed"),
                TaxCode.Create(null, "IVAT-STD", "Input VAT (standard)", TaxKind.InputVat, 15m, from, null, null, TaxRounding.Nearest, verify, "seed"));
            // AIT, TDS and VDS rates depend on the supplier/payment category, so none are guessed here: define them on the tax code screen.
            await db.SaveChangesAsync();
        }

        private static async Task GrantAsync(RoleManager<ApplicationRole> roles, string roleName, IEnumerable<string> permissions)
        {
            var role = await roles.FindByNameAsync(roleName);
            if (role is null) return;
            var existing = (await roles.GetClaimsAsync(role))
                .Where(c => c.Type == AccountingPermissions.ClaimType).Select(c => c.Value).ToHashSet();
            foreach (var p in permissions.Where(p => !existing.Contains(p)))
                await roles.AddClaimAsync(role, new Claim(AccountingPermissions.ClaimType, p));
        }
    }
}
