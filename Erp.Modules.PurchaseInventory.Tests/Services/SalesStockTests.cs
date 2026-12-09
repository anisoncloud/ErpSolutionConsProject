using Erp.Core.Contracts.Inventory;
using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Erp.Modules.PurchaseInventory.Tests.Services
{
    /// <summary>The stock contract for Sales: issues below zero, the cost correction when goods arrive, idempotency, returns.</summary>
    public class SalesStockTests : ServiceTestBase
    {
        private SalesStockService Stock() => new(Uow());

        private Task<IReadOnlyList<SaleStockResult>> SellAsync(decimal quantity, string key, int? productId = null) =>
            Stock().IssueForSaleAsync(new[] { new SaleIssueRequest(key, productId ?? ProductId, WarehouseId, quantity, 1, "DN-1") }, "seller");

        /// <summary>An approved order for 10 goods at the given price, received in full.</summary>
        private async Task ReceiveAsync(decimal quantity, decimal price)
        {
            var id = await Purchasing().SaveOrderAsync(new OrderEditDto
            {
                SupplierId = SupplierId, ExpectedDate = Today, PaymentTermsDays = 30,
                Lines = { new OrderLineEditDto { ProductId = ProductId, Quantity = quantity, UnitPrice = price } }
            });
            await Purchasing().SubmitOrderAsync(id);
            await Purchasing(As("boss")).ApproveOrderAsync(id);
            await PostedReceiptAsync(id, quantity);
        }

        private List<StockMovement> Movements(StockMovementType type)
        {
            using var db = Db();
            return db.Set<StockMovement>().Where(m => m.Type == type).OrderBy(m => m.Id).ToList();
        }

        [Fact]
        public async Task A_sale_can_take_stock_below_zero_at_the_average_cost()
        {
            await ReceiveAsync(6, 5);   // 6 at 5 = 30
            var r = Assert.Single(await SellAsync(10, "DN:1:1"));
            Assert.Equal((50m, true, false, Today), (r.Cost, r.Stocked, r.AlreadyDone, r.Date));
            Assert.Equal((-4m, -20m), await HeldAsync());
            var m = Assert.Single(Movements(StockMovementType.SaleIssue));
            Assert.Equal((-10m, -50m, 5m, "DN:1:1"), (m.Quantity, m.Value, m.UnitCost, m.SourceKey));
        }

        [Fact]
        public async Task With_nothing_in_stock_the_last_purchase_cost_is_used()
        {
            // Never received: the product's purchase price (5).
            Assert.Equal(10m, Assert.Single(await SellAsync(2, "a")).Cost);
            Assert.Equal((-2m, -10m), await HeldAsync());
        }

        [Fact]
        public async Task Goods_arriving_after_a_sale_below_zero_correct_its_cost()
        {
            await ReceiveAsync(6, 5);
            await SellAsync(10, "DN:1:1");       // 4 sold short at 5
            await ReceiveAsync(10, 8);           // they really cost 8: 4 x 3 = 12 more cost of sales

            Assert.Equal((6m, 48m), await HeldAsync());   // what is left is worth the new cost
            var c = Assert.Single(await Stock().ListCostCorrectionsAsync(10));
            Assert.Equal((12m, "A"), (c.Amount, c.ProductCode));
            Assert.Equal((0m, -12m), (Movements(StockMovementType.NegativeStockCorrection)[0].Quantity, Movements(StockMovementType.NegativeStockCorrection)[0].Value));
        }

        [Fact]
        public async Task A_receipt_smaller_than_the_shortfall_keeps_the_rest_at_its_old_cost()
        {
            await SellAsync(4, "a");             // 4 short at 5 = -20
            await ReceiveAsync(1, 9);            // 1 covered at 9: 4 more cost
            Assert.Equal((-3m, -15m), await HeldAsync());
            Assert.Equal(4m, Assert.Single(await Stock().ListCostCorrectionsAsync(10)).Amount);
        }

        [Fact]
        public async Task A_cheaper_arrival_gives_cost_back()
        {
            await SellAsync(2, "a");             // 2 short at 5
            await ReceiveAsync(2, 4);
            Assert.Equal((0m, 0m), await HeldAsync());   // nothing left, no value left behind
            Assert.Equal(-2m, Assert.Single(await Stock().ListCostCorrectionsAsync(10)).Amount);
        }

        [Fact]
        public async Task The_same_source_key_moves_stock_once()
        {
            await ReceiveAsync(6, 5);
            await SellAsync(2, "DN:1:1");
            var again = Assert.Single(await SellAsync(2, "DN:1:1"));
            Assert.Equal((true, 10m, 2m), (again.AlreadyDone, again.Cost, again.Quantity));
            Assert.Equal((4m, 20m), await HeldAsync());
            await Assert.ThrowsAsync<StockRejectedException>(() => Stock().ReturnFromSaleAsync(
                new[] { new SaleReturnRequest("DN:1:1", ProductId, WarehouseId, 2, 10, 1, "DN-1") }, "x"));
        }

        [Fact]
        public async Task A_warehouse_can_refuse_sales_below_zero()
        {
            await ReceiveAsync(2, 5);
            await Inventory().SaveWarehouseAsync(new WarehouseDto { Id = WarehouseId, Code = "MAIN", Name = "Main", IsActive = true, AllowNegativeSales = false });
            Assert.False(Assert.Single(await Stock().ListWarehousesAsync()).AllowNegativeSales);
            var ex = await Assert.ThrowsAsync<StockRejectedException>(() => SellAsync(3, "a"));
            Assert.Contains("in stock", ex.Message);
            await SellAsync(2, "b");
            Assert.Equal((0m, 0m), await HeldAsync());
        }

        [Fact]
        public async Task A_service_moves_nothing_and_returns_put_back_the_exact_cost()
        {
            var service = Assert.Single(await SellAsync(1, "s", ServiceId));
            Assert.Equal((false, 0m), (service.Stocked, service.Cost));

            await ReceiveAsync(4, 5);
            await SellAsync(4, "out");
            var back = Assert.Single(await Stock().ReturnFromSaleAsync(new[] { new SaleReturnRequest("back", ProductId, WarehouseId, 4, 20, 1, "DN-1") }, "x"));
            Assert.Equal((20m, false), (back.Cost, back.AlreadyDone));
            Assert.Equal((4m, 20m), await HeldAsync());
            Assert.Single(Movements(StockMovementType.SaleReturn));
            Assert.Empty(await Stock().ListCostCorrectionsAsync(10));
        }

        [Fact]
        public async Task Purchase_and_inventory_issues_still_refuse_negative_stock()
        {
            await SellAsync(1, "a");
            var issue = await Documents().SaveIssueAsync(new IssueEditDto
            {
                WarehouseId = WarehouseId, IssueDate = Today, IssuedTo = "Workshop", Lines = { new IssueLineEditDto { ProductId = ProductId, Quantity = 1 } }
            });
            await Refused(() => Documents().PostIssueAsync(issue), "in stock");
        }

        [Fact]
        public async Task An_adjustment_into_negative_stock_also_settles_the_shortfall()
        {
            await SellAsync(3, "a");             // 3 short at 5
            var id = await Documents(As("alice")).SaveAdjustmentAsync(new AdjustmentEditDto
            {
                WarehouseId = WarehouseId, AdjustmentDate = Today, Reason = "found",
                Lines = { new AdjustmentLineEditDto { ProductId = ProductId, Quantity = 3, UnitCost = 6 } }
            });
            await Documents(As("alice")).SubmitAdjustmentAsync(id);
            await Documents(As("boss")).ApproveAdjustmentAsync(id);
            Assert.Equal((0m, 0m), await HeldAsync());
            Assert.Equal(3m, Assert.Single(await Stock().ListCostCorrectionsAsync(10)).Amount);
        }

        [Fact]
        public void Balance_arithmetic_for_sales_below_zero()
        {
            var b = new StockBalance();
            b.Receive(2, 10.5m);                                   // 2 worth 21
            Assert.Equal(52.5m, b.IssueForSale(5, 0));             // at the average, through zero
            Assert.Equal((-3m, -31.5m), (b.Quantity, b.Value));
            Assert.Equal(31.5m, b.IssueForSale(3, 0));             // still the average while negative
            Assert.Equal((-6m, -63m), (b.Quantity, b.Value));
            // 6 arrive at 12 (72): the 6 sold short at 10.5 really cost 12, so 9 more cost of sales and nothing left.
            var correction = b.ShortfallCorrection(6, 72);
            Assert.Equal(9m, correction);
            b.Receive(6, 12);
            b.ApplyCorrection(correction);
            Assert.Equal((0m, 0m), (b.Quantity, b.Value));
            Assert.Equal(0m, new StockBalance().ShortfallCorrection(5, 50));   // nothing short, nothing to correct
        }
    }
}
