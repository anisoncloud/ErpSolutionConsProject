using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Xunit;

namespace Erp.Modules.PurchaseInventory.Tests
{
    public class RfqTests
    {
        private static readonly DateTime Today = new(2026, 12, 2);

        private static Rfq Draft()
        {
            var rfq = Rfq.Create("RFQ-2026-0001", "Office supplies", null, Today.AddDays(7), Today, "alice");
            rfq.SetLines(new[] { new RfqLineInput(10, 5, null), new RfqLineInput(11, 2, "Blue") }, "alice");
            rfq.SetSuppliers(new[] { 1, 2, 3 }, "alice");
            // Ids are assigned by the database; give them here so quotations can refer to the lines.
            var n = 100;
            foreach (var l in rfq.Lines) l.Id = ++n;
            return rfq;
        }

        private static Rfq Sent()
        {
            var rfq = Draft();
            rfq.Send(Today, "alice");
            return rfq;
        }

        private static QuotationInput Quote(Rfq rfq, decimal price1, decimal? price2 = null, DateTime? validUntil = null, int leadTime = 5)
        {
            var lines = new List<QuotationLineInput> { new(rfq.Lines.First().Id, price1, 5, null) };
            if (price2 is decimal p2) lines.Add(new(rfq.Lines.Last().Id, p2, 2, null));
            return new QuotationInput("Q-1", Today, validUntil, 30, leadTime, null, lines);
        }

        [Fact]
        public void New_rfq_is_a_draft_with_its_number()
        {
            var rfq = Draft();
            Assert.Equal(RfqStatus.Draft, rfq.Status);
            Assert.Equal("RFQ-2026-0001", rfq.Number);
            Assert.Equal(2, rfq.Lines.Count);
            Assert.Equal(3, rfq.Suppliers.Count);
        }

        [Fact]
        public void Due_date_in_the_past_is_refused()
            => Assert.Throws<PiDomainException>(() => Rfq.Create("RFQ-1", "x", null, Today.AddDays(-1), Today, null));

        [Fact]
        public void Title_is_required()
            => Assert.Throws<PiDomainException>(() => Rfq.Create("RFQ-1", " ", null, Today, Today, null));

        [Fact]
        public void Duplicate_product_and_zero_quantity_are_refused()
        {
            var rfq = Rfq.Create("RFQ-1", "x", null, Today, Today, null);
            Assert.Throws<PiDomainException>(() => rfq.SetLines(new[] { new RfqLineInput(1, 1, null), new RfqLineInput(1, 2, null) }, null));
            Assert.Throws<PiDomainException>(() => rfq.SetLines(new[] { new RfqLineInput(1, 0, null) }, null));
            Assert.Throws<PiDomainException>(() => rfq.SetLines(Array.Empty<RfqLineInput>(), null));
        }

        [Fact]
        public void Changing_lines_keeps_the_rows_of_products_that_stay()
        {
            var rfq = Draft();
            var keep = rfq.Lines.First(l => l.ProductId == 10);
            rfq.SetLines(new[] { new RfqLineInput(10, 9, "x"), new RfqLineInput(12, 1, null) }, "bob");
            Assert.Same(keep, rfq.Lines.First(l => l.ProductId == 10));
            Assert.Equal(9, keep.Quantity);
            Assert.DoesNotContain(rfq.Lines, l => l.ProductId == 11);
            Assert.Contains(rfq.Lines, l => l.ProductId == 12);
        }

        [Fact]
        public void Cannot_send_without_lines_or_suppliers()
        {
            var empty = Rfq.Create("RFQ-1", "x", null, Today, Today, null);
            Assert.Throws<PiDomainException>(() => empty.Send(Today, null));
            empty.SetLines(new[] { new RfqLineInput(1, 1, null) }, null);
            Assert.Throws<PiDomainException>(() => empty.Send(Today, null));
        }

        [Fact]
        public void Sent_rfq_cannot_be_edited()
        {
            var rfq = Sent();
            Assert.Equal(RfqStatus.Sent, rfq.Status);
            Assert.Equal(Today, rfq.IssueDate);
            Assert.Throws<PiDomainException>(() => rfq.SetLines(new[] { new RfqLineInput(1, 1, null) }, null));
            Assert.Throws<PiDomainException>(() => rfq.SetSuppliers(new[] { 9 }, null));
            Assert.Throws<PiDomainException>(() => rfq.SetHeader("y", null, Today, Today, null));
        }

        [Fact]
        public void Quotation_needs_an_invited_supplier_and_a_sent_rfq()
        {
            var draft = Draft();
            Assert.Throws<PiDomainException>(() => draft.RecordQuotation(1, Quote(draft, 10), Today, null));
            var rfq = Sent();
            Assert.Throws<PiDomainException>(() => rfq.RecordQuotation(99, Quote(rfq, 10), Today, null));
        }

        [Fact]
        public void One_quotation_per_supplier()
        {
            var rfq = Sent();
            rfq.RecordQuotation(1, Quote(rfq, 10), Today, null);
            Assert.Throws<PiDomainException>(() => rfq.RecordQuotation(1, Quote(rfq, 9), Today, null));
        }

        [Fact]
        public void Quotation_total_is_price_times_quantity_and_starts_a_log()
        {
            var rfq = Sent();
            var q = rfq.RecordQuotation(1, Quote(rfq, 10, 25), Today, "bob");
            Assert.Equal(5 * 10m + 2 * 25m, q.Total);
            Assert.Single(q.NegotiationNotes);
            Assert.True(q.NegotiationNotes.First().IsSystem);
        }

        [Fact]
        public void Quoted_price_must_be_positive_and_line_must_belong_to_the_rfq()
        {
            var rfq = Sent();
            Assert.Throws<PiDomainException>(() => rfq.RecordQuotation(1, new QuotationInput(null, Today, null, 0, 0, null, new[] { new QuotationLineInput(rfq.Lines.First().Id, 0, 1, null) }), Today, null));
            Assert.Throws<PiDomainException>(() => rfq.RecordQuotation(1, new QuotationInput(null, Today, null, 0, 0, null, new[] { new QuotationLineInput(999, 1, 1, null) }), Today, null));
            Assert.Throws<PiDomainException>(() => rfq.RecordQuotation(1, new QuotationInput(null, Today, null, 0, 0, null, Array.Empty<QuotationLineInput>()), Today, null));
        }

        [Fact]
        public void Revising_prices_is_logged_with_old_and_new_totals()
        {
            var rfq = Sent();
            var q = rfq.RecordQuotation(1, Quote(rfq, 10, 25), Today, null);
            q.Id = 500;
            rfq.ReviseQuotation(500, Quote(rfq, 8, 25), Today, "bob");
            Assert.Equal(5 * 8m + 50m, q.Total);
            Assert.Equal(2, q.NegotiationNotes.Count);
            Assert.Contains("100.00", q.NegotiationNotes.Last().Text);
            Assert.Contains("90.00", q.NegotiationNotes.Last().Text);
        }

        [Fact]
        public void Negotiation_note_needs_text()
        {
            var rfq = Sent();
            var q = rfq.RecordQuotation(1, Quote(rfq, 10), Today, null);
            q.Id = 500;
            rfq.AddNegotiationNote(500, "Asked for 5% off", "bob");
            Assert.Equal(2, q.NegotiationNotes.Count);
            Assert.Throws<PiDomainException>(() => rfq.AddNegotiationNote(500, " ", "bob"));
        }

        [Fact]
        public void Closed_rfq_takes_no_new_quotation_but_can_still_be_negotiated()
        {
            var rfq = Sent();
            var q = rfq.RecordQuotation(1, Quote(rfq, 10, 25), Today, null);
            q.Id = 500;
            rfq.Close("alice");
            Assert.Throws<PiDomainException>(() => rfq.RecordQuotation(2, Quote(rfq, 9, 25), Today, null));
            rfq.AddNegotiationNote(500, "Still talking", "bob");
            rfq.ReviseQuotation(500, Quote(rfq, 9, 25), Today, "bob");
        }

        private static (Rfq rfq, SupplierQuotation a, SupplierQuotation b) TwoQuotes()
        {
            var rfq = Sent();
            var a = rfq.RecordQuotation(1, Quote(rfq, 10, 25), Today, null); a.Id = 500;
            var b = rfq.RecordQuotation(2, Quote(rfq, 9, 25), Today, null); b.Id = 501;
            return (rfq, a, b);
        }

        [Fact]
        public void Award_selects_one_rejects_the_others_and_ends_the_rfq()
        {
            var (rfq, a, b) = TwoQuotes();
            rfq.Award(501, "Lowest price, shorter lead time", Today, "carol");
            Assert.Equal(RfqStatus.Awarded, rfq.Status);
            Assert.Equal(501, rfq.AwardedQuotationId);
            Assert.Equal(QuotationStatus.Awarded, b.Status);
            Assert.Equal(QuotationStatus.Rejected, a.Status);
            Assert.Equal("carol", rfq.AwardedBy);
            Assert.Throws<PiDomainException>(() => rfq.Award(500, "again", Today, null));
            Assert.Throws<PiDomainException>(() => rfq.Cancel("no", null));
        }

        [Fact]
        public void Award_needs_a_reason()
        {
            var (rfq, _, _) = TwoQuotes();
            Assert.Throws<PiDomainException>(() => rfq.Award(500, " ", Today, null));
        }

        [Fact]
        public void Partial_or_expired_quotation_cannot_be_awarded()
        {
            var rfq = Sent();
            var partial = rfq.RecordQuotation(1, Quote(rfq, 10), Today, null); partial.Id = 500;
            var expired = rfq.RecordQuotation(2, Quote(rfq, 9, 25, validUntil: Today.AddDays(1)), Today, null); expired.Id = 501;
            Assert.Throws<PiDomainException>(() => rfq.Award(500, "cheap", Today, null));
            Assert.Throws<PiDomainException>(() => rfq.Award(501, "cheap", Today.AddDays(2), null));
            rfq.Award(501, "cheap", Today, null);
        }

        [Fact]
        public void Cancel_needs_a_reason_and_blocks_further_work()
        {
            var rfq = Sent();
            Assert.Throws<PiDomainException>(() => rfq.Cancel(" ", null));
            rfq.Cancel("Not needed any more", "alice");
            Assert.Equal(RfqStatus.Cancelled, rfq.Status);
            Assert.Throws<PiDomainException>(() => rfq.RecordQuotation(1, Quote(rfq, 10), Today, null));
            Assert.Throws<PiDomainException>(() => rfq.Close(null));
        }
    }
}
