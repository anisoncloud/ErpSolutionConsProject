using Erp.Core.Contracts.Construction;
using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Security;
using Erp.Modules.PurchaseInventory.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Erp.Modules.PurchaseInventory.Tests.Services
{
    /// <summary>Direct purchases without Accounting: stock, rules, projects and their site stores.</summary>
    public class DirectPurchaseTests : ServiceTestBase
    {
        private readonly FakeProjects _projects = new();

        private DirectPurchaseService Purchases(TestUser? user = null) => new(Uow(), user ?? As("site"), null, _projects);

        private DirectPurchaseEditDto Cash(params DirectPurchaseLineEditDto[] lines) => new()
        {
            PurchaseDate = Today, WarehouseId = WarehouseId, VendorName = "Rahim Hardware", Payment = DirectPurchasePayment.Cash,
            CashAccountCode = "CASH", Lines = lines.ToList()
        };

        private DirectPurchaseLineEditDto Line(decimal quantity, decimal price, int? product = null, decimal? trucks = null) =>
            new() { ProductId = product ?? ProductId, Quantity = quantity, UnitPrice = price, TruckCount = trucks, VehicleNo = "DHAKA-MA-11", ChallanNo = "C-1" };

        private List<StockMovement> Movements()
        {
            using var db = Db();
            return db.Set<StockMovement>().OrderBy(m => m.Id).ToList();
        }

        [Fact]
        public async Task Posting_puts_each_line_into_stock_at_its_own_rate()
        {
            // Two trucks of the same sand at different rates, and a carrying charge that is not stocked.
            var id = await Purchases().SaveAsync(Cash(Line(400, 50, trucks: 1), Line(800, 52.5m, trucks: 2), Line(1, 1500, ServiceId)));
            var draft = (await Purchases().GetAsync(id))!;
            Assert.StartsWith($"DP-{Today.Year}-", draft.Number);
            Assert.Equal(400 * 50 + 800 * 52.5m + 1500, draft.Total);
            Assert.Equal((0m, 0m), await HeldAsync());

            await Purchases().PostAsync(id);

            Assert.Equal((1200m, 62_000m), await HeldAsync());
            var moves = Movements();
            Assert.Equal(2, moves.Count);
            Assert.All(moves, m => Assert.Equal(StockMovementType.DirectPurchase, m.Type));
            Assert.Equal(new[] { 50m, 52.5m }, moves.Select(m => m.UnitCost));
            Assert.Equal(new[] { 400m, 1200m }, moves.Select(m => m.BalanceQuantity));
            var posted = (await Purchases().GetAsync(id))!;
            Assert.Equal(DirectPurchaseStatus.Posted, posted.Status);
            Assert.Equal(3m, posted.Lines.Sum(l => l.TruckCount ?? 0));
            Assert.Equal("site", posted.PostedBy);
            await Refused(() => Purchases().PostAsync(id), "draft");
        }

        [Fact]
        public async Task A_draft_can_be_edited_and_cancelled()
        {
            var id = await Purchases().SaveAsync(Cash(Line(10, 500)));
            var form = (await Purchases().GetForEditAsync(id))!;
            form.Lines[0].Quantity = 12;
            form.BillNo = "M-77";
            await Purchases().SaveAsync(form);
            var saved = (await Purchases().GetAsync(id))!;
            Assert.Equal(6000m, saved.Total);
            Assert.Equal("M-77", saved.BillNo);

            await Refused(() => Purchases().CancelAsync(id, ""), "reason");
            await Purchases().CancelAsync(id, "bought twice");
            Assert.Equal(DirectPurchaseStatus.Cancelled, (await Purchases().GetAsync(id))!.Status);
            Assert.Null(await Purchases().GetForEditAsync(id));
            await Refused(() => Purchases().PostAsync(id), "draft");
        }

        [Fact]
        public async Task Seller_and_payment_rules()
        {
            var noSeller = Cash(Line(1, 1));
            noSeller.VendorName = " ";
            await Refused(() => Purchases().SaveAsync(noSeller), "who was paid");

            var creditNoSupplier = Cash(Line(1, 1));
            creditNoSupplier.Payment = DirectPurchasePayment.Credit;
            await Refused(() => Purchases().SaveAsync(creditNoSupplier), "on credit");

            var noCashAccount = Cash(Line(1, 1));
            noCashAccount.CashAccountCode = null;
            await Refused(() => Purchases().SaveAsync(noCashAccount), "cash or bank account");

            // From a supplier on credit: the shop name is dropped and no cash account is kept.
            var credit = Cash(Line(5, 100));
            credit.SupplierId = SupplierId;
            credit.Payment = DirectPurchasePayment.Credit;
            var id = await Purchases().SaveAsync(credit);
            var saved = (await Purchases().GetAsync(id))!;
            Assert.Equal("Seven Traders", saved.SellerName);
            Assert.Null(saved.CashAccountCode);
            Assert.Equal(DirectPurchasePayment.Credit, saved.Payment);
        }

        [Fact]
        public async Task Lines_are_checked()
        {
            await Refused(() => Purchases().SaveAsync(Cash()), "at least one product");
            await Refused(() => Purchases().SaveAsync(Cash(Line(0, 5))), "greater than zero");
            await Refused(() => Purchases().SaveAsync(Cash(Line(1, -5))), "negative");
            await Refused(() => Purchases().SaveAsync(Cash(Line(1, 5, 9999))), "not active");
            var future = Cash(Line(1, 5));
            future.PurchaseDate = Today.AddDays(1);
            await Refused(() => Purchases().SaveAsync(future), "future");
        }

        [Fact]
        public async Task Permissions_are_checked()
        {
            await Refused(() => Purchases(As("x", PurchaseInventoryPermissions.DirectPurchaseManage)).SaveAsync(Cash(Line(1, 5))), "permission");
            var id = await Purchases().SaveAsync(Cash(Line(1, 5)));
            await Refused(() => Purchases(As("x", PurchaseInventoryPermissions.DirectPurchasePost)).PostAsync(id), "permission");
        }

        [Fact]
        public async Task Reversing_takes_the_goods_out_again_unless_they_were_used()
        {
            var id = await Purchases().SaveAsync(Cash(Line(10, 500)));
            await Purchases().PostAsync(id);
            var issue = await Documents().SaveIssueAsync(new IssueEditDto
            {
                WarehouseId = WarehouseId, IssueDate = Today, IssuedTo = "Site", Lines = { new IssueLineEditDto { ProductId = ProductId, Quantity = 4 } }
            });
            await Documents().PostIssueAsync(issue);
            await Refused(() => Purchases().ReverseAsync(id, "wrong bill"), "cannot be reversed");

            await Documents().ReverseIssueAsync(issue, "not used");
            await Purchases().ReverseAsync(id, "wrong bill");
            Assert.Equal((0m, 0m), await HeldAsync());
            Assert.Equal(DirectPurchaseStatus.Reversed, (await Purchases().GetAsync(id))!.Status);
            var last = Movements().Last();
            Assert.Equal(StockMovementType.DirectPurchaseReversal, last.Type);
            Assert.Equal(-10m, last.Quantity);
        }

        [Fact]
        public async Task A_project_purchase_goes_into_its_site_store()
        {
            int store;
            using (var db = Db())
            {
                var w = new Warehouse { Code = "SITE-P1", Name = "Site store - P1" };
                db.Add(w);
                db.SaveChanges();
                store = w.Id;
            }
            _projects.Add(new ProjectLookupDto(5, "P1", "Mirpur", store, "Running", true));
            _projects.Add(new ProjectLookupDto(6, "P2", "Uttara", null, "Running", true));
            _projects.Add(new ProjectLookupDto(7, "P3", "Done", null, "Completed", true));

            // Project chosen, store left empty: the project's store.
            var dto = Cash(Line(100, 480));
            dto.WarehouseId = 0;
            dto.ProjectId = 5;
            var id = await Purchases().SaveAsync(dto);
            var saved = (await Purchases().GetAsync(id))!;
            Assert.Equal(store, saved.WarehouseId);
            Assert.Equal("P1 - Mirpur", saved.ProjectLabel);

            // Store chosen without a project: the store's project.
            var byStore = Cash(Line(1, 1));
            byStore.WarehouseId = store;
            Assert.Equal(5, (await Purchases().GetAsync(await Purchases().SaveAsync(byStore)))!.ProjectId);

            // Another project's store, or a completed project: refused.
            var wrong = Cash(Line(1, 1));
            wrong.WarehouseId = store;
            wrong.ProjectId = 6;
            await Refused(() => Purchases().SaveAsync(wrong), "store of project P1");
            var closed = Cash(Line(1, 1));
            closed.ProjectId = 7;
            await Refused(() => Purchases().SaveAsync(closed), "closed");

            // A project without a store needs a store chosen; the main warehouse is fine.
            var noStore = Cash(Line(1, 1));
            noStore.WarehouseId = 0;
            noStore.ProjectId = 6;
            await Refused(() => Purchases().SaveAsync(noStore), "Choose the store");
            noStore.WarehouseId = WarehouseId;
            await Purchases().SaveAsync(noStore);

            var list = await Purchases().ListAsync(projectId: 5);
            Assert.Equal(2, list.Count);
            Assert.All(list, p => Assert.Equal("P1 - Mirpur", p.ProjectLabel));
        }

        [Fact]
        public async Task List_filters_by_seller_and_status()
        {
            await Purchases().SaveAsync(Cash(Line(1, 10)));
            var fromSupplier = Cash(Line(2, 10));
            fromSupplier.SupplierId = SupplierId;
            var id = await Purchases().SaveAsync(fromSupplier);
            await Purchases().PostAsync(id);

            Assert.Equal(2, (await Purchases().ListAsync()).Count);
            Assert.Equal("Seven Traders", Assert.Single(await Purchases().ListAsync(term: "Seven")).SellerName);
            Assert.Equal("Rahim Hardware", Assert.Single(await Purchases().ListAsync(term: "Rahim")).SellerName);
            Assert.Equal(20m, Assert.Single(await Purchases().ListAsync(DirectPurchaseStatus.Posted)).Total);
        }

        private class FakeProjects : IProjectLookup
        {
            private readonly List<ProjectLookupDto> _all = new();
            public void Add(ProjectLookupDto p) => _all.Add(p);
            public Task<IReadOnlyList<ProjectLookupDto>> ListAsync(bool openOnly = true) =>
                Task.FromResult<IReadOnlyList<ProjectLookupDto>>(_all.Where(p => !openOnly || (p.IsActive && p.Status != "Completed")).ToList());
            public Task<ProjectLookupDto?> GetAsync(int id) => Task.FromResult(_all.FirstOrDefault(p => p.Id == id));
            public Task<ProjectLookupDto?> FindByWarehouseAsync(int warehouseId) => Task.FromResult(_all.FirstOrDefault(p => p.WarehouseId == warehouseId));
        }
    }
}
