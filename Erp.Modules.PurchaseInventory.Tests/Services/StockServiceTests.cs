using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Security;
using Xunit;

namespace Erp.Modules.PurchaseInventory.Tests.Services
{
    public class ReceivingServiceTests : ServiceTestBase
    {
        [Fact]
        public async Task Posting_moves_accepted_goods_into_stock_and_onto_the_order()
        {
            var order = await ApprovedOrderAsync();
            var receipt = await InspectedReceiptAsync(order, delivered: 6, accepted: 4, withService: true);
            Assert.Equal((0m, 0m), await HeldAsync());

            await Receiving().PostAsync(receipt);

            var details = (await Purchasing().GetOrderAsync(order))!;
            Assert.Equal(PurchaseOrderStatus.PartiallyReceived, details.Status);
            Assert.Equal(4m, details.Lines.Single(l => l.ProductId == ProductId).ReceivedQuantity);
            Assert.Equal(1m, details.Lines.Single(l => l.ProductId == ServiceId).ReceivedQuantity);
            Assert.Equal((4m, 20m), await HeldAsync());   // the service makes no stock
            await Refused(() => Receiving().PostAsync(receipt));
        }

        [Fact]
        public async Task More_than_ordered_cannot_be_posted()
        {
            var order = await ApprovedOrderAsync();
            await Refused(async () =>
            {
                var id = await InspectedReceiptAsync(order, 11, 11);
                await Receiving().PostAsync(id);
            });
            Assert.Equal((0m, 0m), await HeldAsync());
        }

        [Fact]
        public async Task An_open_receipt_blocks_cancelling_the_order()
        {
            var order = await ApprovedOrderAsync();
            await InspectedReceiptAsync(order, 2, 2);
            await Refused(() => Purchasing().CancelOrderAsync(order, "no longer needed"), "still open");
        }

        [Fact]
        public async Task Reversal_undoes_stock_and_order_and_keeps_both_movements()
        {
            var order = await ApprovedOrderAsync();
            var receipt = await PostedReceiptAsync(order, 10, withService: true);
            Assert.Equal(PurchaseOrderStatus.Received, (await Purchasing().GetOrderAsync(order))!.Status);

            await Receiving().ReverseAsync(receipt, "wrong goods");

            Assert.Equal((0m, 0m), await HeldAsync());
            var details = (await Purchasing().GetOrderAsync(order))!;
            Assert.All(details.Lines, l => Assert.Equal(0m, l.ReceivedQuantity));
            Assert.Equal(2, (await Inventory().GetStockCardAsync(ProductId, null))!.Movements.Count);
        }

        [Fact]
        public async Task Posting_needs_its_permission_and_a_stocked_warehouse_stays_active()
        {
            var receipt = await InspectedReceiptAsync(await ApprovedOrderAsync(), 3, 3);
            await Refused(() => Receiving(As("x", PurchaseInventoryPermissions.ReceiptPost)).PostAsync(receipt), "permission");
            await Receiving().PostAsync(receipt);
            await Refused(() => Inventory().SaveWarehouseAsync(new WarehouseDto { Id = WarehouseId, Code = "MAIN", Name = "Main", IsActive = false }));
        }
    }

    public class StockDocumentServiceTests : ServiceTestBase
    {
        /// <summary>6 goods at 5 in stock.</summary>
        private async Task StockAsync() => await PostedReceiptAsync(await ApprovedOrderAsync(), 6);

        private Task<int> IssueAsync(decimal quantity, DateTime date) => Documents().SaveIssueAsync(new IssueEditDto
        {
            WarehouseId = WarehouseId, IssueDate = date, IssuedTo = "Workshop", Lines = { new IssueLineEditDto { ProductId = ProductId, Quantity = quantity } }
        });

        private async Task<int> SubmittedAdjustmentAsync(decimal quantity, decimal unitCost = 0)
        {
            var id = await Documents(As("alice")).SaveAdjustmentAsync(new AdjustmentEditDto
            {
                WarehouseId = WarehouseId, AdjustmentDate = Today, Reason = "stock count",
                Lines = { new AdjustmentLineEditDto { ProductId = ProductId, Quantity = quantity, UnitCost = unitCost } }
            });
            await Documents(As("alice")).SubmitAdjustmentAsync(id);
            return id;
        }

        [Fact]
        public async Task Issue_and_reversal_restore_the_same_value()
        {
            await StockAsync();
            var tooMany = await IssueAsync(7, Today);
            await Refused(() => Documents().PostIssueAsync(tooMany), "in stock");
            var backdated = await IssueAsync(1, Today.AddDays(-1));
            await Refused(() => Documents().PostIssueAsync(backdated), "earlier date");

            var issue = await IssueAsync(2, Today);
            await Documents().PostIssueAsync(issue);
            Assert.Equal((4m, 20m), await HeldAsync());
            await Documents().ReverseIssueAsync(issue, "not needed");
            Assert.Equal((6m, 30m), await HeldAsync());
            await Refused(() => Documents().ReverseIssueAsync(issue, "again"));
        }

        [Fact]
        public async Task An_adjustment_changes_stock_only_when_someone_else_approves_it()
        {
            await StockAsync();
            var removal = await SubmittedAdjustmentAsync(-1);
            await Refused(() => Documents(As("alice")).ApproveAdjustmentAsync(removal), "someone else");
            Assert.Equal((6m, 30m), await HeldAsync());
            await Documents(As("bob")).ApproveAdjustmentAsync(removal);
            Assert.Equal((5m, 25m), await HeldAsync());

            var addition = await SubmittedAdjustmentAsync(5, unitCost: 7);
            await Documents(As("bob")).ApproveAdjustmentAsync(addition);
            Assert.Equal((10m, 60m), await HeldAsync());
        }

        [Fact]
        public async Task Reports_agree_with_the_balance()
        {
            await StockAsync();
            await Documents().PostIssueAsync(await IssueAsync(2, Today));

            var valuation = Assert.Single(await Reports().ValuationAsync(Today, null));
            Assert.Equal((4m, 20m), (valuation.ClosingQuantity, valuation.ClosingValue));
            Assert.Empty(await Reports().ValuationAsync(Today.AddDays(-1), null));

            var summary = Assert.Single(await Reports().SummaryAsync(Today, Today, WarehouseId));
            Assert.Equal((0m, 6m, 2m, 4m), (summary.OpeningQuantity, summary.InQuantity, summary.OutQuantity, summary.ClosingQuantity));

            using (var db = Db())
            {
                db.Set<Product>().Single(p => p.Id == ProductId).ReorderLevel = 20;
                db.SaveChanges();
            }
            var reorder = Assert.Single(await Reports().ReorderAsync());
            Assert.Equal((4m, 4m, 12m), (reorder.OnHand, reorder.OnOrder, reorder.Shortfall));
        }
    }
}
