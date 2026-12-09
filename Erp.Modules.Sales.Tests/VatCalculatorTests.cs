using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Services;
using Xunit;

namespace Erp.Modules.Sales.Tests
{
    public class VatCalculatorTests
    {
        private static VatLineInput Excl(decimal qty, decimal price, decimal rate = 15, decimal discount = 0) => new(qty, price, false, rate, discount);
        private static VatLineInput Incl(decimal qty, decimal price, decimal rate = 15, decimal discount = 0) => new(qty, price, true, rate, discount);

        [Fact]
        public void Before_vat_prices_add_vat_on_top()
        {
            var r = VatCalculator.Calculate(new[] { Excl(2, 100), Excl(2, 50, discount: 10) }, VatRounding.PerRate);
            Assert.Equal((200m, 30m, 230m), (r.Lines[0].Net, r.Lines[0].Vat, r.Lines[0].Total));
            Assert.Equal((90m, 13.5m, 103.5m), (r.Lines[1].Net, r.Lines[1].Vat, r.Lines[1].Total));
            Assert.Equal((290m, 43.5m, 333.5m), (r.Net, r.Vat, r.Total));
            Assert.False(r.Overridden);
        }

        [Fact]
        public void Vat_inclusive_prices_keep_their_total_and_split_out_the_vat()
        {
            var r = VatCalculator.Calculate(new[] { Incl(1, 115), Incl(3, 9.99m) }, VatRounding.PerLine);
            Assert.Equal((100m, 15m, 115m), (r.Lines[0].Net, r.Lines[0].Vat, r.Lines[0].Total));
            // 29.97 × 15 / 115 = 3.909...
            Assert.Equal((26.06m, 3.91m, 29.97m), (r.Lines[1].Net, r.Lines[1].Vat, r.Lines[1].Total));
            Assert.Equal(144.97m, r.Total);   // exactly the shelf prices
            Assert.Equal(r.Net + r.Vat, r.Total);
        }

        [Fact]
        public void Per_line_rounding_can_differ_from_per_rate_rounding_and_per_rate_shares_the_difference()
        {
            var lines = new[] { Excl(1, 0.10m), Excl(1, 0.10m), Excl(1, 0.10m) };   // 0.015 VAT each
            var perLine = VatCalculator.Calculate(lines, VatRounding.PerLine);
            var perRate = VatCalculator.Calculate(lines, VatRounding.PerRate);
            Assert.Equal(0.06m, perLine.Vat);
            Assert.Equal(0.05m, perRate.Vat);
            Assert.Equal(0.05m, perRate.Lines.Sum(l => l.Vat));   // lines add up to the invoice
            Assert.All(perRate.Lines, l => Assert.Equal(l.Net + l.Vat, l.Total));
        }

        [Fact]
        public void Inclusive_and_exclusive_lines_mix_on_one_invoice()
        {
            var r = VatCalculator.Calculate(new[] { Excl(1, 100), Incl(1, 115) }, VatRounding.PerRate);
            Assert.Equal((200m, 30m, 230m), (r.Net, r.Vat, r.Total));
            var summary = Assert.Single(r.ByRate);
            Assert.Equal((15m, 200m, 30m), (summary.RatePercent, summary.Net, summary.Vat));
        }

        [Fact]
        public void Vat_is_summed_by_rate()
        {
            var r = VatCalculator.Calculate(new[] { Excl(1, 100, 15), Excl(1, 200, 5), Excl(1, 50, 0) }, VatRounding.PerRate);
            Assert.Equal(new[] { 0m, 5m, 15m }, r.ByRate.Select(b => b.RatePercent));
            Assert.Equal(new[] { 0m, 10m, 15m }, r.ByRate.Select(b => b.Vat));
            Assert.Equal(25m, r.Vat);
        }

        [Fact]
        public void A_custom_rate_replaces_every_line_rate()
        {
            var r = VatCalculator.Calculate(new[] { Excl(1, 100, 15), Incl(1, 105, 15) }, VatRounding.PerRate, VatOverride.Rate(5));
            Assert.Equal((200m, 10m, 210m), (r.Net, r.Vat, r.Total));
            Assert.Equal(10m, r.CalculatedVat);
            Assert.True(r.Overridden);
            Assert.All(r.Lines, l => Assert.Equal(5m, l.RatePercent));
        }

        [Fact]
        public void A_typed_vat_amount_keeps_the_net_and_changes_the_total()
        {
            var r = VatCalculator.Calculate(new[] { Excl(1, 100) }, VatRounding.PerRate, VatOverride.Typed(12));
            Assert.Equal(15m, r.CalculatedVat);
            Assert.Equal((100m, 12m, 112m), (r.Net, r.Vat, r.Total));
            Assert.True(r.Overridden);
        }

        [Theory]
        [InlineData(0, 10, 15, 0, "quantity")]
        [InlineData(1, -1, 15, 0, "price cannot be negative")]
        [InlineData(1, 10, 15, 11, "more than the line amount")]
        [InlineData(1, 10, 15, -1, "discount cannot be negative")]
        [InlineData(1, 10, 101, 0, "between 0 and 100")]
        public void Bad_lines_are_refused(decimal qty, decimal price, decimal rate, decimal discount, string message)
        {
            var ex = Assert.Throws<SalesDomainException>(() => VatCalculator.Calculate(new[] { Excl(qty, price, rate, discount) }, VatRounding.PerLine));
            Assert.Contains(message, ex.Message);
        }

        [Fact]
        public void Bad_overrides_and_empty_documents_are_refused()
        {
            Assert.Throws<SalesDomainException>(() => VatCalculator.Calculate(Array.Empty<VatLineInput>(), VatRounding.PerLine));
            Assert.Throws<SalesDomainException>(() => VatCalculator.Calculate(new[] { Excl(1, 1) }, VatRounding.PerLine, new VatOverride(5, 1)));
            Assert.Throws<SalesDomainException>(() => VatCalculator.Calculate(new[] { Excl(1, 1) }, VatRounding.PerLine, VatOverride.Typed(-1)));
            Assert.Throws<SalesDomainException>(() => VatCalculator.Calculate(new[] { Excl(1, 1) }, VatRounding.PerLine, VatOverride.Rate(120)));
        }
    }
}
