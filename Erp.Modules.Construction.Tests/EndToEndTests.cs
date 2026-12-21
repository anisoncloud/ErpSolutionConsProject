using Erp.Core.Contracts.Accounting;
using Erp.Infrastructure.Data;
using Erp.Infrastructure.Seed;
using Erp.Modules.Construction.DTOs;
using Erp.Modules.Construction.Entities;
using Erp.Modules.Construction.Enums;
using Erp.Modules.Construction.Services;
using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using A = Erp.Modules.Accounting;

namespace Erp.Modules.Construction.Tests
{
    /// <summary>
    /// The whole site flow on the real seeder, Purchase &amp; Inventory and Accounting services: buy, issue, spend, pay a
    /// contractor and the staff, then check that the project cost equals what Accounting holds under the project's cost center.
    /// </summary>
    public class EndToEndTests : ServiceTestBase
    {
        private static readonly DateTime Today = DateTime.Today;
        private string _cash = "", _bulb = "";
        private int _cement, _bulbId, _projectId;

        private async Task SetUpAsync()
        {
            using (var db = Db())
            {
                var roots = Enum.GetValues<A.Enums.AccountType>()
                    .ToDictionary(t => t, t => A.Entities.Account.CreateRoot(null, $"{(int)t}000", t.ToString(), t));
                var chart = A.Services.ChartTemplates.Build(roots);
                db.AddRange(roots.Values);
                db.AddRange(chart);
                db.Add(A.Entities.Account.CreateChild(chart.First(a => a.Name == "Current Liabilities"), "GRNI", "Goods received not invoiced", false));
                db.Add(A.Entities.Account.CreateChild(roots[A.Enums.AccountType.Expense], "PPV", "Price differences", false));
                await db.SaveChangesAsync();
            }
            var services = new ServiceCollection().AddScoped(_ => Db()).BuildServiceProvider();
            using (var scope = services.CreateScope()) await ConstructionSeeder.SeedAsync(scope.ServiceProvider);

            using (var db = Db())
            {
                string Code(string name) => db.Set<A.Entities.Account>().Single(a => a.Name == name && !a.IsGroup).Code;
                _cash = Code("Cash in Hand");
                _cement = db.Set<Product>().Single(p => p.Code == "CEM-OPC").Id;
                var cement = db.Set<Product>().Single(p => p.Id == _cement);
                var bulb = new Product { Code = "BULB-X", Name = "LED bulb", CategoryId = cement.CategoryId, UnitOfMeasureId = cement.UnitOfMeasureId, IsStocked = false };
                db.Add(bulb);
                await db.SaveChangesAsync();
                _bulbId = bulb.Id;
                _bulb = Code("Miscellaneous Site Expenses");
                await Posting().SaveSettingsAsync(new PostingSettingsDto
                {
                    InventoryAccount = Code("Inventory"), GrniAccount = "GRNI", NonStockAccount = _bulb, ConsumptionAccount = Code("Material Consumed"),
                    AdjustmentAccount = Code("Miscellaneous Site Expenses"), PriceVarianceAccount = "PPV", PriceTolerancePercent = 2
                });
            }
            _projectId = await Projects().SaveAsync(new ProjectFormDto
            {
                Code = "p1", Name = "Mirpur building", StartDate = Today.AddMonths(-2), Budget = 1_000_000, Status = ProjectStatus.Running
            });
        }

        private IPurchaseAccountingGateway Gateway()
        {
            var uow = new UnitOfWork(Db());
            var user = new Everyone();
            var audit = new A.Services.AuditService(uow, user);
            return new A.Services.PurchaseAccountingGateway(uow, user, new A.Services.AccountingIntegrationService(uow, user, audit),
                new A.Services.VoucherService(uow, user, audit, new A.Services.BangladeshTaxPolicy(), new NoEvents()));
        }

        private AccountingPostingService Posting() => new(new UnitOfWork(Db()), new Everyone(), Gateway(), projects: Lookup());

        private List<A.Entities.Voucher> Vouchers()
        {
            using var db = Db();
            return db.Set<A.Entities.Voucher>().Include(v => v.Lines).Where(v => !v.IsDeleted).ToList();
        }

        [Fact]
        public async Task The_project_cost_matches_the_ledger_under_its_cost_center()
        {
            await SetUpAsync();
            var everyone = new Everyone();

            // 1. Buy 100 bags of cement at 500 and 10 bulbs at 120 for cash, for the project.
            var purchases = new DirectPurchaseService(new UnitOfWork(Db()), everyone, Gateway(), Lookup());
            var dp = await purchases.SaveAsync(new DirectPurchaseEditDto
            {
                PurchaseDate = Today, ProjectId = _projectId, VendorName = "Rahim Hardware", Payment = DirectPurchasePayment.Cash, CashAccountCode = _cash,
                Lines =
                {
                    new DirectPurchaseLineEditDto { ProductId = _cement, Quantity = 100, UnitPrice = 500 },
                    new DirectPurchaseLineEditDto { ProductId = _bulbId, Quantity = 10, UnitPrice = 120 }
                }
            });
            await new DirectPurchaseService(new UnitOfWork(Db()), everyone, Gateway(), Lookup()).PostAsync(dp);

            // 2. Use 40 bags on the roof.
            var documents = new StockDocumentService(new UnitOfWork(Db()), everyone, Lookup());
            var issue = await documents.SaveIssueAsync(new IssueEditDto { ProjectId = _projectId, IssueDate = Today, WorkArea = "Roof",
                Lines = { new IssueLineEditDto { ProductId = _cement, Quantity = 40 } } });
            await new StockDocumentService(new UnitOfWork(Db()), everyone, Lookup()).PostIssueAsync(issue);
            await Posting().SendAllAsync();

            // 3. Tea for the workers.
            int tea;
            using (var db = Db()) tea = db.Set<ExpenseHead>().Single(h => h.Name == "Tea and snacks").Id;
            var expense = await new SiteExpenseService(new UnitOfWork(Db()), As("site"), Gateway()).SaveAsync(new SiteExpenseEditDto
            {
                ProjectId = _projectId, ExpenseDate = Today, PaymentAccountCode = _cash, Lines = { new SiteExpenseLineEditDto { ExpenseHeadId = tea, Amount = 500 } }
            });
            await new SiteExpenseService(new UnitOfWork(Db()), As("site"), Gateway()).PostAsync(expense);

            // 4. A contractor's bill of 100,000, of which 70,000 is paid.
            ContractorService Contractors() => new(new UnitOfWork(Db()), As("site"), Gateway());
            var karim = await Contractors().SaveContractorAsync(new ContractorDto { Name = "Karim" });
            var wo = await Contractors().SaveWorkOrderAsync(new WorkOrderDto { ProjectId = _projectId, ContractorId = karim, Description = "Rod binding", AgreedAmount = 200_000 });
            foreach (var (kind, amount) in new[] { (ContractorTransactionKind.Bill, 100_000m), (ContractorTransactionKind.Payment, 70_000m) })
            {
                var id = await Contractors().SaveTransactionAsync(new ContractorTransactionDto { Kind = kind, WorkOrderId = wo, TransactionDate = Today, Amount = amount, PaymentAccountCode = _cash });
                await Contractors().PostTransactionAsync(id);
            }

            // 5. Two staff on the month's salary sheet; the guard had 1,000 in advance, cut from this month.
            SalaryService Salary() => new(new UnitOfWork(Db()), As("site"), Gateway());
            var advance = await Salary().SaveAdvanceAsync(new StaffAdvanceDto { ProjectId = _projectId, Name = "Guard Jalil", AdvanceDate = Today.AddMonths(-1), Amount = 1_000, PaymentAccountCode = _cash });
            await Salary().PostAdvanceAsync(advance);
            var sheet = await Salary().SaveSheetAsync(new SalarySheetEditDto
            {
                ProjectId = _projectId, Year = Today.Year, Month = Today.Month, PaymentDate = Today, PaymentAccountCode = _cash,
                Lines =
                {
                    new SalaryLineDto { Name = "Guard Jalil", Gross = 12_000, AdvanceDeduction = 1_000, OtherDeduction = 400 },
                    new SalaryLineDto { Name = "Engineer Rafiq", Gross = 40_000 }
                }
            });
            await Salary().PostSheetAsync(sheet);

            // The reports, on the real material report.
            var reports = new ProjectReportService(new UnitOfWork(Db()), new ProjectMaterialReport(new UnitOfWork(Db())));
            var cost = (await reports.ProjectCostAsync(_projectId))!;
            Assert.Equal((20_000m, 1_200m, 500m, 100_000m, 51_600m), (cost.MaterialConsumed, cost.NotStocked, cost.SiteExpenses, cost.ContractorBills, cost.Salaries));
            Assert.Equal(173_300m, cost.Total);
            Assert.Equal((50_000m, 30_000m, 30_000m), (cost.MaterialsBought, cost.MaterialsInStore, cost.OwedToContractors));

            var cement = (await reports.MaterialPurchasesAsync(_projectId, null, null)).Summary.Single(r => r.ProductId == _cement);
            Assert.Equal((100m, 500m, 50_000m, "BAG"), (cement.Quantity, cement.AverageRate, cement.FromShops, cement.Unit));
            var left = (await reports.MaterialBalanceAsync(_projectId, Today, Today)).Single(r => r.ProductId == _cement);
            Assert.Equal((100m, 40m, 60m), (left.Received, left.Issued, left.Closing));

            // Accounting: every voucher balances, and the lines under cost center P1 add up to the project cost.
            var vouchers = Vouchers();
            Assert.Equal(7, vouchers.Count);   // purchase, issue, expense, bill, payment, advance, salary
            Assert.All(vouchers, v => Assert.Equal(v.Lines.Sum(l => l.Debit), v.Lines.Sum(l => l.Credit)));
            var underP1 = vouchers.SelectMany(v => v.Lines).Where(l => l.CostCenter == "P1").Sum(l => l.Debit - l.Credit);
            Assert.Equal(cost.Total, underP1);
        }

        private class Everyone : IPurchaseInventoryUserContext, A.Services.IAccountingUserContext
        {
            public Guid? UserId => Guid.Empty;
            public string? UserName => "everyone";
            public int? CompanyId => null;
            public string? IpAddress => null;
            public string CorrelationId => "tests";
            public bool HasPermission(string permission) => true;
        }

        private class NoEvents : A.Services.IAccountingEventPublisher
        {
            public Task PublishAsync<TEvent>(TEvent accountingEvent) where TEvent : IAccountingEvent => Task.CompletedTask;
        }
    }
}
