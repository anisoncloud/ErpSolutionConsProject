using Erp.Infrastructure.Data;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Services;
using Erp.Modules.Construction.Entities;
using Erp.Modules.PurchaseInventory.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Infrastructure.Seed
{
    /// <summary>
    /// Idempotent starter data for construction sites. Admin gets the Construction permissions through IdentitySeeder
    /// (PermissionCatalog.AdminDefaults). Adds what is missing, matched by code or name, and never changes or recreates
    /// anything the users have edited or deleted:
    /// <list type="bullet">
    /// <item>units used on sites (bag, CFT, ton, ...);</item>
    /// <item>a "Construction materials" category tree, and the usual materials, only on the run that creates that tree;</item>
    /// <item>a "Project Costs" expense group with one account per kind of site cost, and a "Staff Advances" asset account,
    /// only once the chart has its root accounts. No payable control account is added: a second one would stop Purchase
    /// from creating suppliers (see SupplierPartyService).</item>
    /// <item>an ordinary (not control) "Contractor Payable" liability account under Current Liabilities, and Construction's
    /// settings pointing contractor bills at it and at "Contractor Charges", only while there are no settings; the salary
    /// accounts ("Site Staff Salary", "Staff Advances") are filled in while both are empty.</item>
    /// <item>the usual site expense heads (labour payment, tips, tea and snacks, ...) mapped to those accounts, only while
    /// there are no heads at all and the accounts exist.</item>
    /// </list>
    /// </summary>
    public static class ConstructionSeeder
    {
        public const string RootCategoryCode = "CONSTRUCTION";
        public const string ProjectCostGroup = "Project Costs";
        public const string StaffAdvanceAccount = "Staff Advances";
        /// <summary>An ordinary liability account (not a control account): Purchase needs the only payable control account.</summary>
        public const string ContractorPayableAccount = "Contractor Payable";

        /// <summary>The accounts of the "Project Costs" group, in order. Later slices map their posting settings to these names.</summary>
        public static readonly string[] ProjectCostAccounts =
        {
            "Material Consumed", "Labour Wages", "Labour Tips and Bakshish", "Contractor Charges", "Site Staff Salary",
            "Site Food and Water", "Transport and Carrying", "Site Utilities", "Miscellaneous Site Expenses"
        };

        public static async Task SeedAsync(IServiceProvider services)
        {
            var db = services.GetRequiredService<AppDbContext>();
            await SeedUnitsAsync(db);
            await SeedCatalogAsync(db);
            await SeedAccountsAsync(db);
            await SeedExpenseHeadsAsync(db);
            await SeedSettingsAsync(db);
        }

        private static async Task SeedSettingsAsync(AppDbContext db)
        {
            var accounts = await db.Set<Account>().Where(a => !a.IsDeleted).ToListAsync();
            var salary = accounts.FirstOrDefault(a => !a.IsGroup && a.AccountType == AccountType.Expense && a.Name == "Site Staff Salary");
            var advance = accounts.FirstOrDefault(a => !a.IsGroup && a.AccountType == AccountType.Asset && a.Name == StaffAdvanceAccount);
            var existing = await db.Set<ConstructionSetting>().FirstOrDefaultAsync();
            if (existing is not null)
            {
                if (existing.SalaryAccount is null && existing.StaffAdvanceAccount is null && salary is not null && advance is not null)
                {
                    existing.SalaryAccount = salary.Code;
                    existing.StaffAdvanceAccount = advance.Code;
                    await db.SaveChangesAsync();
                }
                return;
            }
            var cost = accounts.FirstOrDefault(a => !a.IsGroup && a.AccountType == AccountType.Expense && a.Name == "Contractor Charges");
            var payable = accounts.FirstOrDefault(a => !a.IsGroup && a.AccountType == AccountType.Liability && a.Name == ContractorPayableAccount);
            if (payable is null)
            {
                var parent = accounts.FirstOrDefault(a => a.AccountType == AccountType.Liability && a.IsGroup && a.Name == "Current Liabilities")
                             ?? accounts.FirstOrDefault(a => a.ParentId == null && a.AccountType == AccountType.Liability && a.IsGroup);
                if (parent is null) return;   // no chart yet
                payable = Account.CreateChild(parent, NextCode(parent, accounts), ContractorPayableAccount, isGroup: false);
                db.Set<Account>().Add(payable);
            }
            if (cost is null) { await db.SaveChangesAsync(); return; }   // the payable account is kept; settings wait for the cost account
            db.Set<ConstructionSetting>().Add(new ConstructionSetting
            {
                ContractorCostAccount = cost.Code, ContractorPayableAccount = payable.Code, SalaryAccount = salary?.Code,
                StaffAdvanceAccount = salary is null ? null : advance?.Code, CreatedBy = "seed"
            });
            await db.SaveChangesAsync();
        }

        /// <summary>Head name, the "Project Costs" account it goes to, description.</summary>
        public static readonly (string Head, string Account, string Description)[] ExpenseHeads =
        {
            ("Labour payment", "Labour Wages", "Daily or weekly payment to labourers or the labour sardar"),
            ("Labour tips / bakshish", "Labour Tips and Bakshish", "Tips and bakshish to labourers"),
            ("Tea and snacks", "Site Food and Water", "Tea, biscuits and snacks on site"),
            ("Drinking water", "Site Food and Water", "Water jars and bottles"),
            ("Transport and carrying", "Transport and Carrying", "Van, rickshaw, truck hire, loading and unloading"),
            ("Electricity and utilities", "Site Utilities", "Site electricity, water connection, generator fuel"),
            ("Small items and tools", "Miscellaneous Site Expenses", "Small items not kept in stock"),
            ("Miscellaneous", "Miscellaneous Site Expenses", "Anything else")
        };

        private static async Task SeedExpenseHeadsAsync(AppDbContext db)
        {
            if (await db.Set<ExpenseHead>().AnyAsync()) return;
            var group = await db.Set<Account>().FirstOrDefaultAsync(a => !a.IsDeleted && a.IsGroup && a.Name == ProjectCostGroup);
            if (group is null) return;
            var accounts = await db.Set<Account>().Where(a => !a.IsDeleted && a.ParentId == group.Id).ToDictionaryAsync(a => a.Name, a => a.Code);
            foreach (var (head, account, description) in ExpenseHeads)
                if (accounts.TryGetValue(account, out var code))
                    db.Set<ExpenseHead>().Add(ExpenseHead.Create(head, code, description, "seed"));
            await db.SaveChangesAsync();
        }

        private static async Task SeedUnitsAsync(AppDbContext db)
        {
            var units = new[]
            {
                ("BAG", "Bag"), ("CFT", "Cubic feet"), ("SFT", "Square feet"), ("RFT", "Running feet"), ("TRUCK", "Truck"),
                ("TON", "Ton"), ("KG", "Kilogram"), ("PCS", "Piece"), ("COIL", "Coil"), ("SET", "Set"), ("LTR", "Litre"), ("M", "Metre")
            };
            var existing = await db.Set<UnitOfMeasure>().Where(u => !u.IsDeleted).Select(u => u.Code).ToListAsync();
            var have = existing.ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var (code, name) in units.Where(u => !have.Contains(u.Item1)))
                db.Set<UnitOfMeasure>().Add(new UnitOfMeasure { Code = code, Name = name, CreatedBy = "seed" });
            await db.SaveChangesAsync();
        }

        private static async Task SeedCatalogAsync(AppDbContext db)
        {
            // Run once: if the tree exists (or existed and was deleted), the users own it.
            if (await db.Set<ProductCategory>().AnyAsync(c => c.Code == RootCategoryCode)) return;

            var root = new ProductCategory { Code = RootCategoryCode, Name = "Construction materials", CreatedBy = "seed" };
            db.Set<ProductCategory>().Add(root);
            await db.SaveChangesAsync();

            var categories = new[]
            {
                ("CON-CEMENT", "Cement"), ("CON-SAND", "Sand"), ("CON-STONE", "Stone and chips"), ("CON-BRICK", "Bricks"),
                ("CON-ROD", "Rod and steel"), ("CON-ELEC", "Electrical"), ("CON-PLUMB", "Plumbing"), ("CON-SANIT", "Sanitary"),
                ("CON-HARDW", "Hardware"), ("CON-MISC", "Other site materials")
            };
            var taken = (await db.Set<ProductCategory>().Select(c => c.Code).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var byCode = new Dictionary<string, ProductCategory>(StringComparer.OrdinalIgnoreCase);
            foreach (var (code, name) in categories.Where(c => !taken.Contains(c.Item1)))
            {
                var c = new ProductCategory { Code = code, Name = name, ParentId = root.Id, CreatedBy = "seed" };
                db.Set<ProductCategory>().Add(c);
                byCode[code] = c;
            }
            await db.SaveChangesAsync();

            var units = await db.Set<UnitOfMeasure>().Where(u => !u.IsDeleted).ToDictionaryAsync(u => u.Code.ToUpper(), u => u.Id);
            // Code, name, category, stock unit. Quantities are always kept in the stock unit (sand and stone in CFT, rod in ton).
            var products = new[]
            {
                ("CEM-OPC", "Cement (OPC)", "CON-CEMENT", "BAG"),
                ("CEM-PCC", "Cement (PCC)", "CON-CEMENT", "BAG"),
                ("SAND-LOCAL", "Sand (local)", "CON-SAND", "CFT"),
                ("SAND-SYLHET", "Sand (Sylhet / coarse)", "CON-SAND", "CFT"),
                ("STONE-CHIPS", "Stone chips", "CON-STONE", "CFT"),
                ("BRICK-CHIPS", "Brick chips (khoa)", "CON-STONE", "CFT"),
                ("BRICK-1", "Bricks (1st class)", "CON-BRICK", "PCS"),
                ("BRICK-PICKET", "Bricks (picket)", "CON-BRICK", "PCS"),
                ("ROD-10", "MS rod 10 mm", "CON-ROD", "TON"),
                ("ROD-12", "MS rod 12 mm", "CON-ROD", "TON"),
                ("ROD-16", "MS rod 16 mm", "CON-ROD", "TON"),
                ("ROD-20", "MS rod 20 mm", "CON-ROD", "TON"),
                ("BINDING-WIRE", "Binding wire", "CON-ROD", "KG"),
                ("ELEC-WIRE", "Electric wire", "CON-ELEC", "COIL"),
                ("ELEC-SWITCH", "Switch", "CON-ELEC", "PCS"),
                ("ELEC-SOCKET", "Plug socket", "CON-ELEC", "PCS"),
                ("ELEC-BULB", "Bulb / light", "CON-ELEC", "PCS"),
                ("ELEC-SHADE", "Light shade", "CON-ELEC", "PCS"),
                ("PUMP", "Water pump", "CON-PLUMB", "PCS"),
                ("PVC-PIPE", "PVC pipe", "CON-PLUMB", "RFT")
            };
            var takenProducts = (await db.Set<Product>().Select(p => p.Code).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var (code, name, category, unit) in products)
            {
                if (takenProducts.Contains(code) || !byCode.TryGetValue(category, out var cat) || !units.TryGetValue(unit, out var unitId)) continue;
                db.Set<Product>().Add(new Product { Code = code, Name = name, CategoryId = cat.Id, UnitOfMeasureId = unitId, IsStocked = true, CreatedBy = "seed" });
            }
            await db.SaveChangesAsync();
        }

        private static async Task SeedAccountsAsync(AppDbContext db)
        {
            var accounts = await db.Set<Account>().Where(a => !a.IsDeleted).ToListAsync();
            if (accounts.Count == 0) return;   // AccountingSeeder creates the roots first; nothing to hang the accounts on yet

            var expenseRoot = accounts.FirstOrDefault(a => a.ParentId == null && a.AccountType == AccountType.Expense && a.IsGroup);
            if (expenseRoot is not null && !accounts.Any(a => a.AccountType == AccountType.Expense && a.Name == ProjectCostGroup))
            {
                var group = Account.CreateChild(expenseRoot, NextCode(expenseRoot, accounts), ProjectCostGroup, isGroup: true);
                db.Set<Account>().Add(group);
                accounts.Add(group);
                await db.SaveChangesAsync();
                foreach (var name in ProjectCostAccounts)
                {
                    var account = Account.CreateChild(group, NextCode(group, accounts), name, isGroup: false);
                    db.Set<Account>().Add(account);
                    accounts.Add(account);
                }
                await db.SaveChangesAsync();
            }

            if (!accounts.Any(a => a.AccountType == AccountType.Asset && a.Name == StaffAdvanceAccount))
            {
                var parent = accounts.FirstOrDefault(a => a.AccountType == AccountType.Asset && a.IsGroup && a.Name == "Current Assets")
                             ?? accounts.FirstOrDefault(a => a.ParentId == null && a.AccountType == AccountType.Asset && a.IsGroup);
                if (parent is not null)
                {
                    db.Set<Account>().Add(Account.CreateChild(parent, NextCode(parent, accounts), StaffAdvanceAccount, isGroup: false));
                    await db.SaveChangesAsync();
                }
            }
        }

        private static string NextCode(Account parent, IEnumerable<Account> accounts)
            => AccountCodePolicy.SuggestNext(parent, accounts.Where(a => a.ParentId == parent.Id).Select(a => a.Code));
    }
}
