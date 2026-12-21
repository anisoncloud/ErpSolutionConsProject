using Erp.Infrastructure.Seed;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Construction.DTOs;
using Erp.Modules.Construction.Entities;
using Erp.Modules.Construction.Enums;
using Erp.Modules.Construction.Security;
using Erp.Modules.PurchaseInventory.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Erp.Modules.Construction.Tests
{
    public class ProjectServiceTests : ServiceTestBase
    {
        private static ProjectFormDto New(string code = "p-001", string name = "Mirpur building") => new()
        {
            Code = code, Name = name, Address = "Mirpur 10, Dhaka", ClientName = "Owner", StartDate = new DateTime(2026, 1, 1),
            ExpectedEndDate = new DateTime(2027, 6, 30), Budget = 25_000_000m, Status = ProjectStatus.Running
        };

        [Fact]
        public async Task Creating_a_project_creates_its_site_store()
        {
            var id = await Projects().SaveAsync(New());

            using var db = Db();
            var project = await db.Set<Project>().SingleAsync(p => p.Id == id);
            Assert.Equal("P-001", project.Code);   // codes are upper case
            Assert.Equal(ProjectStatus.Running, project.Status);
            Assert.NotNull(project.WarehouseId);
            var store = await db.Set<Warehouse>().SingleAsync(w => w.Id == project.WarehouseId);
            Assert.Equal("SITE-P-001", store.Code);
            Assert.Equal("Site store - Mirpur building", store.Name);
            Assert.Equal("Mirpur 10, Dhaka", store.Address);
            Assert.False(store.AllowNegativeSales);
            Assert.Equal("site", project.CreatedBy);
        }

        [Fact]
        public async Task Editing_keeps_the_code_and_renames_the_store()
        {
            var id = await Projects().SaveAsync(New());
            var dto = (await Projects().GetAsync(id))!;
            dto.Code = "CHANGED";
            dto.Name = "Mirpur tower";
            dto.Address = "Mirpur 11";
            dto.Status = ProjectStatus.OnHold;
            await Projects().SaveAsync(dto);

            using var db = Db();
            var project = await db.Set<Project>().SingleAsync();
            Assert.Equal("P-001", project.Code);
            Assert.Equal(ProjectStatus.OnHold, project.Status);
            var store = await db.Set<Warehouse>().SingleAsync(w => w.Id == project.WarehouseId);
            Assert.Equal("Site store - Mirpur tower", store.Name);
            Assert.Equal("Mirpur 11", store.Address);
        }

        [Fact]
        public async Task A_code_is_used_once()
        {
            await Projects().SaveAsync(New("P-001"));
            await Refused(() => Projects().SaveAsync(New(" p-001 ", "Other")), "already exists");
        }

        [Theory]
        [InlineData("", "required")]
        [InlineData("P 001", "letters, digits")]
        [InlineData("ABCDEFGHIJKLMNOP", "up to 15")]
        public async Task Bad_codes_are_refused(string code, string message)
            => await Refused(() => Projects().SaveAsync(New(code)), message);

        [Fact]
        public async Task Dates_and_budget_are_checked()
        {
            var backwards = New();
            backwards.ExpectedEndDate = new DateTime(2025, 1, 1);
            await Refused(() => Projects().SaveAsync(backwards), "end date");

            var negative = New();
            negative.Budget = -1;
            await Refused(() => Projects().SaveAsync(negative), "negative");

            var noName = New(name: " ");
            await Refused(() => Projects().SaveAsync(noName), "name is required");
        }

        [Fact]
        public async Task Managing_needs_the_permission()
            => await Refused(() => Projects(As("viewer", ConstructionPermissions.ProjectManage)).SaveAsync(New()), "permission");

        [Fact]
        public async Task An_existing_warehouse_with_the_store_code_is_reused()
        {
            using (var db = Db())
            {
                db.Add(new Warehouse { Code = "SITE-P-001", Name = "Old store", IsActive = false });
                await db.SaveChangesAsync();
            }
            var id = await Projects().SaveAsync(New());

            using var check = Db();
            Assert.Equal(1, await check.Set<Warehouse>().CountAsync());
            var store = await check.Set<Warehouse>().SingleAsync();
            Assert.True(store.IsActive);
            Assert.Equal(store.Id, (await check.Set<Project>().SingleAsync(p => p.Id == id)).WarehouseId);
        }

        [Fact]
        public async Task Lookup_lists_open_projects_and_finds_by_store()
        {
            var running = await Projects().SaveAsync(New("P-001"));
            var done = New("P-002", "Finished house");
            done.Status = ProjectStatus.Completed;
            var doneId = await Projects().SaveAsync(done);

            var open = await Lookup().ListAsync();
            Assert.Equal(new[] { "P-001" }, open.Select(p => p.Code));
            Assert.Equal(2, (await Lookup().ListAsync(openOnly: false)).Count);

            var finished = await Lookup().GetAsync(doneId);
            Assert.Equal("Completed", finished!.Status);
            var byStore = await Lookup().FindByWarehouseAsync(finished.WarehouseId!.Value);
            Assert.Equal(doneId, byStore!.Id);
            Assert.Null(await Lookup().FindByWarehouseAsync(9999));
            Assert.NotEqual(running, doneId);
        }

        [Fact]
        public async Task List_searches_and_filters()
        {
            await Projects().SaveAsync(New("P-001", "Mirpur building"));
            var other = New("P-002", "Uttara house");
            other.Status = ProjectStatus.Planning;
            await Projects().SaveAsync(other);

            Assert.Single(await Projects().ListAsync("Uttara"));   // SQL Server ignores case; the in-memory provider does not
            Assert.Single(await Projects().ListAsync(status: ProjectStatus.Running));
            Assert.Equal(2, (await Projects().ListAsync()).Count);
        }
    }

    public class ConstructionSeederTests : ServiceTestBase
    {
        private async Task SeedAsync()
        {
            var services = new ServiceCollection().AddScoped(_ => Db()).BuildServiceProvider();
            using var scope = services.CreateScope();
            await ConstructionSeeder.SeedAsync(scope.ServiceProvider);
        }

        [Fact]
        public async Task Seeds_units_materials_and_accounts_once()
        {
            using (var db = Db())
            {
                db.AddRange(
                    Account.CreateRoot(null, "1", "Assets", AccountType.Asset),
                    Account.CreateRoot(null, "2", "Liabilities", AccountType.Liability),
                    Account.CreateRoot(null, "5", "Expenses", AccountType.Expense));
                db.Add(new UnitOfMeasure { Code = "PCS", Name = "Piece" });
                await db.SaveChangesAsync();
            }

            await SeedAsync();
            await SeedAsync();

            using var check = Db();
            var units = await check.Set<UnitOfMeasure>().Select(u => u.Code).ToListAsync();
            Assert.Equal(units.Count, units.Distinct().Count());
            Assert.Contains("BAG", units);
            Assert.Contains("CFT", units);
            Assert.Contains("TON", units);

            var cement = await check.Set<Product>().Include(p => p.UnitOfMeasure).SingleAsync(p => p.Code == "CEM-OPC");
            Assert.Equal("BAG", cement.UnitOfMeasure!.Code);
            Assert.Equal("TON", (await check.Set<Product>().Include(p => p.UnitOfMeasure).SingleAsync(p => p.Code == "ROD-12")).UnitOfMeasure!.Code);
            Assert.Equal(20, await check.Set<Product>().CountAsync());

            var accounts = await check.Set<Account>().ToListAsync();
            var group = accounts.Single(a => a.Name == ConstructionSeeder.ProjectCostGroup);
            Assert.True(group.IsGroup);
            Assert.Equal("5-1", group.Code);
            var costs = accounts.Where(a => a.ParentId == group.Id).OrderBy(a => a.Code).ToList();
            Assert.Equal(ConstructionSeeder.ProjectCostAccounts, costs.Select(a => a.Name));
            Assert.All(costs, a => Assert.Equal(AccountType.Expense, a.AccountType));
            Assert.Equal("5-1-1", costs[0].Code);
            Assert.Single(accounts, a => a.Name == ConstructionSeeder.StaffAdvanceAccount && a.AccountType == AccountType.Asset);
            Assert.DoesNotContain(accounts, a => a.IsControlAccount);

            var heads = await check.Set<Erp.Modules.Construction.Entities.ExpenseHead>().ToListAsync();
            Assert.Equal(ConstructionSeeder.ExpenseHeads.Length, heads.Count);   // the second run added none
            var labour = heads.Single(h => h.Name == "Labour payment");
            Assert.Equal(costs.Single(a => a.Name == "Labour Wages").Code, labour.AccountCode);
            Assert.Equal(heads.Single(h => h.Name == "Tea and snacks").AccountCode, heads.Single(h => h.Name == "Drinking water").AccountCode);

            var payable = accounts.Single(a => a.Name == ConstructionSeeder.ContractorPayableAccount);
            Assert.Equal((AccountType.Liability, false, false), (payable.AccountType, payable.IsGroup, payable.IsControlAccount));
            var settings = await check.Set<Erp.Modules.Construction.Entities.ConstructionSetting>().SingleAsync();
            Assert.Equal(costs.Single(a => a.Name == "Contractor Charges").Code, settings.ContractorCostAccount);
            Assert.Equal(payable.Code, settings.ContractorPayableAccount);
            Assert.Equal(costs.Single(a => a.Name == "Site Staff Salary").Code, settings.SalaryAccount);
            Assert.Equal(accounts.Single(a => a.Name == ConstructionSeeder.StaffAdvanceAccount).Code, settings.StaffAdvanceAccount);
        }

        [Fact]
        public async Task Deleted_materials_are_not_brought_back()
        {
            await SeedAsync();
            using (var db = Db())
            {
                db.Remove(await db.Set<Product>().SingleAsync(p => p.Code == "PUMP"));
                await db.SaveChangesAsync();
            }
            await SeedAsync();

            using var check = Db();
            Assert.False(await check.Set<Product>().AnyAsync(p => p.Code == "PUMP"));
        }

        [Fact]
        public async Task Without_a_chart_no_account_is_made()
        {
            await SeedAsync();
            using var check = Db();
            Assert.False(await check.Set<Account>().AnyAsync());
            Assert.False(await check.Set<Erp.Modules.Construction.Entities.ExpenseHead>().AnyAsync());
        }
    }
}
