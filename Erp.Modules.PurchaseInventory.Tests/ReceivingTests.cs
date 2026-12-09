using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Xunit;

namespace Erp.Modules.PurchaseInventory.Tests
{
    public class GoodsReceiptTests
    {
        private static readonly DateTime Today = new(2026, 12, 3);

        private static GoodsReceipt Draft()
        {
            var grn = GoodsReceipt.Create("GRN-2026-0001", 1, 2, 3, Today, Today.AddDays(-5), "CH-7", null, Today, "store");
            grn.SetLines(new[] { new ReceiptLineInput(11, 100, 10, 5m), new ReceiptLineInput(12, 101, 4, 20m) }, "store");
            var n = 0;
            foreach (var l in grn.Lines) l.Id = ++n;
            return grn;
        }

        private static InspectionLineInput[] Results(decimal first, string? reason = null) =>
            new[] { new InspectionLineInput(1, first, reason), new InspectionLineInput(2, 4, null) };

        [Fact]
        public void Header_and_lines_are_validated()
        {
            Assert.Throws<PiDomainException>(() => GoodsReceipt.Create("G", 1, 2, 0, Today, Today, null, null, Today, null));
            Assert.Throws<PiDomainException>(() => GoodsReceipt.Create("G", 1, 2, 3, Today.AddDays(1), Today, null, null, Today, null));
            Assert.Throws<PiDomainException>(() => GoodsReceipt.Create("G", 1, 2, 3, Today.AddDays(-2), Today.AddDays(-1), null, null, Today, null));
            var grn = GoodsReceipt.Create("G", 1, 2, 3, Today, Today, null, null, Today, null);
            Assert.Throws<PiDomainException>(() => grn.SetLines(Array.Empty<ReceiptLineInput>(), null));
            Assert.Throws<PiDomainException>(() => grn.SetLines(new[] { new ReceiptLineInput(1, 1, 0, 1) }, null));
            Assert.Throws<PiDomainException>(() => grn.SetLines(new[] { new ReceiptLineInput(1, 1, 1, 1), new ReceiptLineInput(1, 1, 1, 1) }, null));
        }

        [Fact]
        public void A_receipt_cannot_be_posted_before_inspection()
        {
            Assert.Throws<PiDomainException>(() => Draft().MarkPosted("a", Today));
        }

        [Fact]
        public void Rejected_goods_need_a_reason_and_a_refused_inspection_changes_nothing()
        {
            var grn = Draft();
            Assert.Throws<PiDomainException>(() => grn.Inspect(Results(8), "qc", Today));
            Assert.Throws<PiDomainException>(() => grn.Inspect(Results(11), "qc", Today));
            Assert.Throws<PiDomainException>(() => grn.Inspect(new[] { new InspectionLineInput(1, 10, null) }, "qc", Today));
            Assert.Equal(GoodsReceiptStatus.Draft, grn.Status);
            Assert.All(grn.Lines, l => Assert.Equal(0, l.AcceptedQuantity));

            grn.Inspect(Results(8, "two broken"), "qc", Today);
            var line = grn.Lines.First();
            Assert.Equal(8, line.AcceptedQuantity);
            Assert.Equal(2, line.RejectedQuantity);
            Assert.Equal(GoodsReceiptStatus.Inspected, grn.Status);
            Assert.Equal("qc", grn.InspectedBy);
        }

        [Fact]
        public void Inspected_lines_are_frozen_but_inspection_can_be_repeated()
        {
            var grn = Draft();
            grn.Inspect(Results(8, "two broken"), "qc", Today);
            Assert.Throws<PiDomainException>(() => grn.SetLines(new[] { new ReceiptLineInput(11, 100, 1, 5m) }, null));
            grn.Inspect(Results(10), "qc", Today);
            Assert.Null(grn.Lines.First().RejectionReason);
        }

        [Fact]
        public void Posted_receipts_are_reversed_not_cancelled()
        {
            var grn = Draft();
            Assert.Throws<PiDomainException>(() => grn.MarkReversed("wrong", "a"));
            grn.Inspect(Results(10), "qc", Today);
            grn.MarkPosted("a", Today);
            Assert.Throws<PiDomainException>(() => grn.Cancel("wrong", "a"));
            Assert.Throws<PiDomainException>(() => grn.Inspect(Results(10), "qc", Today));
            Assert.Throws<PiDomainException>(() => grn.MarkReversed("", "a"));
            grn.MarkReversed("wrong warehouse", "a");
            Assert.Equal(GoodsReceiptStatus.Reversed, grn.Status);
        }
    }

    public class StockBalanceTests
    {
        [Fact]
        public void Receipts_average_the_cost()
        {
            var b = new StockBalance();
            Assert.Equal(100m, b.Receive(10, 10));
            b.Receive(30, 14);
            Assert.Equal(40, b.Quantity);
            Assert.Equal(520, b.Value);
            Assert.Equal(13, b.AverageCost);
        }

        [Fact]
        public void Taking_back_uses_the_receipt_cost()
        {
            var b = new StockBalance();
            b.Receive(10, 10);
            b.Receive(30, 14);
            Assert.Equal(420, b.TakeBack(30, 14));
            Assert.Equal(10, b.Quantity);
            Assert.Equal(100, b.Value);
        }

        [Fact]
        public void Emptying_stock_leaves_no_value_behind()
        {
            var b = new StockBalance();
            b.Receive(3, 0.3333m);   // 1.00
            b.Receive(3, 0.3333m);   // 1.00
            b.TakeBack(3, 0.3333m);
            b.TakeBack(3, 0.3333m);
            Assert.Equal(0, b.Quantity);
            Assert.Equal(0, b.Value);
            Assert.Equal(0, b.AverageCost);
        }

        [Fact]
        public void Cannot_take_back_more_than_is_there()
        {
            var b = new StockBalance();
            b.Receive(5, 10);
            Assert.Throws<PiDomainException>(() => b.TakeBack(6, 10));
            Assert.Throws<PiDomainException>(() => b.Receive(0, 10));
            Assert.Throws<PiDomainException>(() => b.Receive(1, -1));
            Assert.Equal(5, b.Quantity);
        }
    }

    public class OrderReceivingVersionTests
    {
        [Fact]
        public void Every_receipt_changes_the_order_row()
        {
            var today = new DateTime(2026, 12, 3);
            var po = PurchaseOrder.Create("PO-1", 1, today, 0, null, null, today, "a");
            po.SetLines(new[] { new OrderLineInput(1, 10, 5) }, "a");
            po.Lines.First().Id = 1;
            po.Submit("a", today);
            po.Approve("b", false, today);
            po.RegisterReceipt(1, 2);
            po.UpdatedAt = default;
            po.RegisterReceipt(1, 2);   // the status stays PartiallyReceived
            Assert.NotEqual(default, po.UpdatedAt);
        }
    }
}
