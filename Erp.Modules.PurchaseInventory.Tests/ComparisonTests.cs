using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Services;
using Xunit;

namespace Erp.Modules.PurchaseInventory.Tests
{
    public class ComparisonTests
    {
        private static readonly DateTime Today = new(2026, 12, 2);
        private static readonly IReadOnlyList<CompareLineInput> Lines = new[]
        {
            new CompareLineInput(1, "P1", "PCS", 10),
            new CompareLineInput(2, "P2", "PCS", 4)
        };

        private static CompareQuoteInput Q(int id, string name, decimal p1, decimal? p2, DateTime? valid = null, QuotationStatus status = QuotationStatus.Received)
        {
            var cells = new List<CompareCellInput> { new(1, p1, 10) };
            if (p2 is decimal x) cells.Add(new(2, x, 4));
            return new CompareQuoteInput(id, id * 10, name, null, 30, 5, valid, status, cells);
        }

        [Fact]
        public void Totals_and_lowest_markers()
        {
            var r = ComparisonBuilder.Build(7, Lines, new[] { Q(1, "A", 10, 20), Q(2, "B", 9, 25) }, Today);
            Assert.Equal(180m, r.Quotations[0].Total);
            Assert.Equal(190m, r.Quotations[1].Total);
            Assert.True(r.Quotations[0].IsLowestTotal);
            Assert.False(r.Quotations[1].IsLowestTotal);
            Assert.False(r.Lines[0].Cells[1].IsLowestPrice);   // 10 vs 9
            Assert.True(r.Lines[0].Cells[2].IsLowestPrice);
            Assert.True(r.Lines[1].Cells[1].IsLowestPrice);    // 20 vs 25
        }

        [Fact]
        public void Partial_quotation_is_not_the_lowest_total()
        {
            var r = ComparisonBuilder.Build(7, Lines, new[] { Q(1, "Partial", 1, null), Q(2, "Full", 9, 25) }, Today);
            Assert.False(r.Quotations[0].CoversAllLines);
            Assert.False(r.Quotations[0].IsLowestTotal);
            Assert.True(r.Quotations[1].IsLowestTotal);
            Assert.True(r.Lines[0].Cells[1].IsLowestPrice);    // its line price still counts
            Assert.False(r.Lines[1].Cells.ContainsKey(1));
        }

        [Fact]
        public void Expired_and_rejected_quotations_are_never_marked()
        {
            var r = ComparisonBuilder.Build(7, Lines, new[]
            {
                Q(1, "Expired", 1, 1, valid: Today.AddDays(-1)),
                Q(2, "Rejected", 2, 2, status: QuotationStatus.Rejected),
                Q(3, "Live", 9, 25)
            }, Today);
            Assert.True(r.Quotations[0].IsExpired);
            Assert.True(r.Quotations.Single(q => q.QuotationId == 3).IsLowestTotal);
            Assert.False(r.Quotations[0].IsLowestTotal);
            Assert.False(r.Quotations[1].IsLowestTotal);
            Assert.True(r.Lines[0].Cells[3].IsLowestPrice);
            Assert.False(r.Lines[0].Cells[1].IsLowestPrice);
        }

        [Fact]
        public void Ties_are_all_marked()
        {
            var r = ComparisonBuilder.Build(7, Lines, new[] { Q(1, "A", 9, 25), Q(2, "B", 9, 25) }, Today);
            Assert.All(r.Quotations, q => Assert.True(q.IsLowestTotal));
        }

        [Fact]
        public void No_quotations_gives_an_empty_grid()
        {
            var r = ComparisonBuilder.Build(7, Lines, Array.Empty<CompareQuoteInput>(), Today);
            Assert.Empty(r.Quotations);
            Assert.Equal(2, r.Lines.Count);
        }
    }
}
