using Erp.Core.Contracts.Construction;
using Erp.Core.Contracts.Inventory;
using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Services;
using Xunit;

namespace Erp.Modules.PurchaseInventory.Tests.Services
{
    /// <summary>What Construction's reports read from Purchase &amp; Inventory.</summary>
    public class ProjectMaterialReportTests : ServiceTestBase
    {
        private readonly FakeProjects _projects = new();
        private readonly int _store;

        public ProjectMaterialReportTests()
        {
            using var db = Db();
            var w = new Warehouse { Code = "SITE-P1", Name = "Site store - P1", AllowNegativeSales = false };
            db.Add(w);
            db.SaveChanges();
            _store = w.Id;
            _projects.Add(new ProjectLookupDto(5, "P1", "Mirpur", _store, "Running", true));
            _projects.Add(new ProjectLookupDto(6, "P2", "Uttara", null, "Running", true));
        }

        private ProjectMaterialReport Report() => new(Uow());
        private ProjectMaterialFilter P1(DateTime? from = null, DateTime? to = null) => new(new[] { 5 }, new[] { _store }, from, to);

        private async Task<int> BuyAsync(int project, int? supplier, params (int Product, decimal Qty, decimal Rate, decimal? Trucks)[] lines)
        {
            var purchases = new DirectPurchaseService(Uow(), As("site"), null, _projects);
            var dto = new DirectPurchaseEditDto
            {
                PurchaseDate = Today, ProjectId = project, WarehouseId = project == 6 ? WarehouseId : 0, SupplierId = supplier,
                VendorName = supplier is null ? "Rahim Hardware" : null, CashAccountCode = "CASH",
                Payment = supplier is null ? Enums.DirectPurchasePayment.Cash : Enums.DirectPurchasePayment.Credit
            };
            foreach (var (product, qty, rate, trucks) in lines)
                dto.Lines.Add(new DirectPurchaseLineEditDto { ProductId = product, Quantity = qty, UnitPrice = rate, TruckCount = trucks });
            var id = await purchases.SaveAsync(dto);
            await purchases.PostAsync(id);
            return id;
        }

        [Fact]
        public async Task Purchase_lines_cover_the_projects_purchases_and_receipts_into_their_stores()
        {
            await BuyAsync(5, null, (ProductId, 10, 5, null), (ServiceId, 1, 30, null));
            await BuyAsync(5, SupplierId, (ProductId, 20, 6, 2));
            await BuyAsync(6, null, (ProductId, 99, 1, null));   // another project
            var reversed = await BuyAsync(5, null, (ProductId, 3, 7, null));
            await new DirectPurchaseService(Uow(), As("site"), null, _projects).ReverseAsync(reversed, "Entered twice");

            var lines = await Report().PurchaseLinesAsync(P1());
            Assert.Equal(3, lines.Count);
            var shop = lines.First(l => l.ProductId == ProductId && !l.HasSupplier);
            Assert.Equal(("Rahim Hardware", 10m, 5m, 50m, 5), (shop.Seller, shop.Quantity, shop.Rate, shop.Amount, shop.ProjectId!.Value));
            var credit = lines.Single(l => l.HasSupplier);
            Assert.Equal(("Seven Traders", 2m, "Direct purchase"), (credit.Seller, credit.Trucks!.Value, credit.Source));
            Assert.False(lines.Single(l => l.ProductId == ServiceId).IsStocked);

            // A goods receipt counts when it went into one of the stores (here the main warehouse stands in for one).
            await PostedReceiptAsync(await ApprovedOrderAsync(), 4);
            var withMain = await Report().PurchaseLinesAsync(new ProjectMaterialFilter(new[] { 5 }, new[] { _store, WarehouseId }));
            var receipt = withMain.Single(l => l.Source == "Goods receipt");
            Assert.Equal((4m, 5m, 20m, (int?)null), (receipt.Quantity, receipt.Rate, receipt.Amount, receipt.ProjectId));
            Assert.Empty(await Report().PurchaseLinesAsync(P1(Today.AddDays(1))));
        }

        [Fact]
        public async Task Issue_lines_and_the_store_balance()
        {
            await BuyAsync(5, null, (ProductId, 100, 5, null));
            var documents = new StockDocumentService(Uow(), As("site"), _projects);
            var issue = await documents.SaveIssueAsync(new IssueEditDto { ProjectId = 5, IssueDate = Today, WorkArea = "Roof slab", Lines = { new IssueLineEditDto { ProductId = ProductId, Quantity = 40 } } });
            await documents.PostIssueAsync(issue);
            await documents.SaveIssueAsync(new IssueEditDto { ProjectId = 5, IssueDate = Today, Lines = { new IssueLineEditDto { ProductId = ProductId, Quantity = 5 } } });   // a draft

            var used = Assert.Single(await Report().IssueLinesAsync(P1()));
            Assert.Equal(("Roof slab", 40m, 200m, "Project P1"), (used.WorkArea, used.Quantity, used.Value, used.IssuedTo));
            Assert.Empty(await Report().IssueLinesAsync(new ProjectMaterialFilter(new[] { 6 }, Array.Empty<int>())));

            var row = Assert.Single(await Report().BalanceAsync(_store, Today, Today));
            Assert.Equal((0m, 100m, 40m, 0m, 60m, 300m), (row.Opening, row.Received, row.Issued, row.Other, row.Closing, row.ClosingValue));
            var later = Assert.Single(await Report().BalanceAsync(_store, Today.AddDays(1), Today.AddDays(1)));
            Assert.Equal((60m, 0m, 60m), (later.Opening, later.Received, later.Closing));
        }
    }
}
