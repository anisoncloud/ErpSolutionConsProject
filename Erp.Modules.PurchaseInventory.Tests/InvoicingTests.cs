using Erp.Core.Contracts.Accounting;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Services;
using Xunit;

namespace Erp.Modules.PurchaseInventory.Tests
{
    public class SupplierInvoiceTests
    {
        private static readonly DateTime Today = new(2026, 12, 3);

        private static SupplierInvoice Draft(decimal price)
        {
            var i = SupplierInvoice.Create("SI-1", 1, 1, "alice");
            i.SetHeader("B-77", Today, null, null, null, null, Today, "alice");
            i.SetLines(new[] { new InvoiceLineInput(1, 1, 10, price, 100m) }, "alice");
            return i;
        }

        [Fact]
        public void Header_and_lines_are_validated()
        {
            var i = SupplierInvoice.Create("SI-1", 1, 1, "a");
            Assert.Throws<PiDomainException>(() => i.SetHeader(" ", Today, null, null, null, null, Today, "a"));
            Assert.Throws<PiDomainException>(() => i.SetHeader("x", Today.AddDays(1), null, null, null, null, Today, "a"));
            Assert.Throws<PiDomainException>(() => i.SetHeader("x", Today, Today.AddDays(-1), null, null, null, Today, "a"));
            Assert.Throws<PiDomainException>(() => i.SetLines(new[] { new InvoiceLineInput(1, 1, 1, 0, 1) }, "a"));
            Assert.Throws<PiDomainException>(() => i.SetLines(new[] { new InvoiceLineInput(1, 1, 1, 1, 1), new InvoiceLineInput(1, 1, 1, 1, 1) }, "a"));
        }

        [Fact]
        public void A_matching_invoice_needs_no_second_person()
        {
            var i = Draft(100);
            i.Approve("alice", 0, false, false, null, Today);
            Assert.Equal(SupplierInvoiceStatus.Approved, i.Status);
            Assert.Throws<PiDomainException>(() => i.SetLines(new[] { new InvoiceLineInput(1, 1, 1, 100, 100) }, "alice"));
        }

        [Theory]
        [InlineData(102, 2, true)]
        [InlineData(98, 2, true)]
        [InlineData(102.01, 2, false)]
        [InlineData(100.01, 0, false)]
        public void The_tolerance_works_both_ways(double price, double tolerance, bool matches) =>
            Assert.Equal(!matches, Draft((decimal)price).HasPriceMismatch((decimal)tolerance));

        [Fact]
        public void A_price_difference_needs_permission_another_person_and_a_reason()
        {
            var i = Draft(110);
            Assert.Throws<PiDomainException>(() => i.Approve("bob", 0, false, false, "agreed", Today));
            Assert.Throws<PiDomainException>(() => i.Approve("alice", 0, true, false, "agreed", Today));
            Assert.Throws<PiDomainException>(() => i.Approve("bob", 0, true, false, "", Today));
            Assert.Equal(SupplierInvoiceStatus.Draft, i.Status);
            i.Approve("bob", 0, true, false, "agreed on the phone", Today);
            Assert.Equal("agreed on the phone", i.MismatchReason);
            Assert.Equal(1100, i.Total);
            Assert.Equal(1000, i.ReceivedTotal);
        }
    }

    public class PostingBuilderTests
    {
        private static readonly PostingSettings S = new()
        {
            InventoryAccount = "INV", GrniAccount = "GRNI", NonStockAccount = "EXP", ConsumptionAccount = "CON",
            AdjustmentAccount = "ADJ", PriceVarianceAccount = "VAR"
        };

        private static string Text(IEnumerable<SystemVoucherLine> lines) =>
            string.Join(" ", lines.Select(l => l.Debit > 0 ? $"Dr:{l.AccountCode}:{l.Debit:0}" : $"Cr:{l.AccountCode}:{l.Credit:0}").OrderBy(x => x));

        private static void Balanced(IReadOnlyCollection<SystemVoucherLine> lines) => Assert.Equal(lines.Sum(l => l.Debit), lines.Sum(l => l.Credit));

        [Fact]
        public void Receipt_and_its_reversal()
        {
            Assert.Equal("Cr:GRNI:150 Dr:EXP:50 Dr:INV:100", Text(PostingBuilder.Receipt(S, 100, 50)));
            Assert.Equal("Cr:EXP:50 Cr:INV:100 Dr:GRNI:150", Text(PostingBuilder.ReceiptReversal(S, 100, 100, 50)));
            var uneven = PostingBuilder.ReceiptReversal(S, 100, 90, 0);   // stock left at a lower value
            Balanced(uneven);
            Assert.Equal("Cr:INV:90 Cr:VAR:10 Dr:GRNI:100", Text(uneven));
        }

        [Fact]
        public void Issue_and_adjustment()
        {
            Assert.Equal("Cr:INV:30 Dr:CON:30", Text(PostingBuilder.Issue(S, 30)));
            Assert.Equal("Cr:CON:30 Dr:INV:30", Text(PostingBuilder.Issue(S, -30)));
            Assert.Equal("Cr:ADJ:25 Dr:INV:25", Text(PostingBuilder.Adjustment(S, 35, 10)));
            Assert.Equal("Cr:INV:10 Dr:ADJ:10", Text(PostingBuilder.Adjustment(S, 0, 10)));
        }

        [Fact]
        public void Invoice_above_and_below_the_received_value()
        {
            var above = PostingBuilder.Invoice(S, 110, 100);
            Assert.Equal(new[] { ("GRNI", 100m), ("VAR", 10m) }, above.Select(l => (l.AccountCode, l.Amount)));
            Assert.Empty(PostingBuilder.InvoiceShortfall(S, 110, 100));

            var below = PostingBuilder.Invoice(S, 90, 100);
            Assert.Equal(new[] { ("GRNI", 90m) }, below.Select(l => (l.AccountCode, l.Amount)));
            // together the two clear the full received value from GRNI
            Assert.Equal("Cr:VAR:10 Dr:GRNI:10", Text(PostingBuilder.InvoiceShortfall(S, 90, 100)));
        }

        [Fact]
        public void The_settings_must_keep_grni_and_inventory_apart()
        {
            S.Validate();
            Assert.Throws<PiDomainException>(() => new PostingSettings().Validate());
            Assert.Throws<PiDomainException>(() => new PostingSettings { InventoryAccount = "A", GrniAccount = "A", NonStockAccount = "B", ConsumptionAccount = "C", AdjustmentAccount = "D", PriceVarianceAccount = "E" }.Validate());
            Assert.Throws<PiDomainException>(() => new PostingSettings { InventoryAccount = "A", GrniAccount = "G", NonStockAccount = "B", ConsumptionAccount = "A", AdjustmentAccount = "D", PriceVarianceAccount = "E" }.Validate());
        }
    }
}
