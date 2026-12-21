using Erp.Core.Contracts.Construction;
using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Services;
using Xunit;

namespace Erp.Modules.PurchaseInventory.Tests.Services
{
    /// <summary>Stock issues for construction projects: project, work area and the site store.</summary>
    public class ProjectIssueTests : ServiceTestBase
    {
        private readonly FakeProjects _projects = new();
        private readonly int _store;

        public ProjectIssueTests()
        {
            using var db = Db();
            var w = new Warehouse { Code = "SITE-P1", Name = "Site store - P1", AllowNegativeSales = false };
            db.Add(w);
            db.SaveChanges();
            _store = w.Id;
            _projects.Add(new ProjectLookupDto(5, "P1", "Mirpur", _store, "Running", true));
            _projects.Add(new ProjectLookupDto(6, "P2", "Uttara", null, "Running", true));
            _projects.Add(new ProjectLookupDto(7, "P3", "Old house", null, "Completed", true));
        }

        private StockDocumentService Issues() => new(Uow(), As("site"), _projects);

        private async Task StockInSiteStoreAsync(decimal quantity)
        {
            var purchases = new DirectPurchaseService(Uow(), As("site"), null, _projects);
            var id = await purchases.SaveAsync(new DirectPurchaseEditDto
            {
                PurchaseDate = Today, ProjectId = 5, VendorName = "Shop", CashAccountCode = "CASH",
                Lines = { new DirectPurchaseLineEditDto { ProductId = ProductId, Quantity = quantity, UnitPrice = 500 } }
            });
            await purchases.PostAsync(id);
        }

        private IssueEditDto Issue(int? project, int warehouse = 0, string issuedTo = "", string? area = "3rd floor slab", decimal quantity = 40) => new()
        {
            ProjectId = project, WarehouseId = warehouse, IssueDate = Today, IssuedTo = issuedTo, WorkArea = area,
            Lines = { new IssueLineEditDto { ProductId = ProductId, Quantity = quantity } }
        };

        [Fact]
        public async Task A_project_issue_comes_from_its_site_store_and_names_the_work_area()
        {
            await StockInSiteStoreAsync(100);
            var id = await Issues().SaveIssueAsync(Issue(5));
            var saved = (await Issues().GetIssueAsync(id))!;
            Assert.Equal("Site store - P1", saved.WarehouseName);
            Assert.Equal("P1 - Mirpur", saved.ProjectLabel);
            Assert.Equal("3rd floor slab", saved.WorkArea);
            Assert.Equal("Project P1", saved.IssuedTo);   // nobody named: the project itself

            await Issues().PostIssueAsync(id);
            using var db = Db();
            Assert.Equal(60m, db.Set<StockBalance>().Single(b => b.WarehouseId == _store).Quantity);
        }

        [Fact]
        public async Task An_issue_from_a_site_store_belongs_to_its_project()
        {
            var id = await Issues().SaveIssueAsync(Issue(null, _store, "Mason Karim", null));
            var saved = (await Issues().GetIssueAsync(id))!;
            Assert.Equal(5, saved.ProjectId);
            Assert.Equal("Mason Karim", saved.IssuedTo);
            Assert.Null(saved.WorkArea);
        }

        [Fact]
        public async Task Wrong_store_closed_project_and_missing_store_are_refused()
        {
            await Refused(() => Issues().SaveIssueAsync(Issue(6, _store)), "store of project P1");
            await Refused(() => Issues().SaveIssueAsync(Issue(7, WarehouseId)), "closed");
            await Refused(() => Issues().SaveIssueAsync(Issue(6)), "Choose the store");
            // Without a project the person is still required.
            await Refused(() => Issues().SaveIssueAsync(Issue(null, WarehouseId)), "issued to");
            // A project without a site store may use the main warehouse.
            var id = await Issues().SaveIssueAsync(Issue(6, WarehouseId));
            Assert.Equal(6, (await Issues().GetIssueAsync(id))!.ProjectId);
        }

        [Fact]
        public async Task Issues_are_listed_per_project()
        {
            await Issues().SaveIssueAsync(Issue(5, area: "Columns"));
            await Issues().SaveIssueAsync(Issue(6, WarehouseId));
            var p1 = Assert.Single(await Issues().ListIssuesAsync(null, null, 5));
            Assert.Equal("Columns", p1.WorkArea);
            Assert.Equal("P1 - Mirpur", p1.ProjectLabel);
            Assert.Single(await Issues().ListIssuesAsync(null, "Columns"));
            Assert.Equal(2, (await Issues().ListIssuesAsync(StockIssueStatus.Draft, null)).Count);
            Assert.Equal(2, (await Issues().ListProjectsAsync()).Count);   // open projects only
        }
    }
}
