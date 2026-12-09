using Erp.Core.Contracts.Inventory;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Services;
using Xunit;

namespace Erp.Modules.Sales.Tests
{
    /// <summary>The pure posting rules: journals balance, and till vouchers group income and VAT by account and code as charged.</summary>
    public class SalesPostingBuilderTests
    {
        private static string Income(CatalogItemKind kind) => kind == CatalogItemKind.Service ? "4200" : "4100";

        [Fact]
        public void Lines_add_up_per_account_and_always_balance()
        {
            var lines = SalesPostingBuilder.Lines(("1110", 10m), ("6900", -10m), ("1120", -5m), ("6900", 5m), ("1110", 0m));
            Assert.Equal(lines.Sum(l => l.Debit), lines.Sum(l => l.Credit));
            Assert.Equal(new[] { ("1110", 10m, 0m), ("6900", 0m, 5m), ("1120", 0m, 5m) }, lines.Select(l => (l.AccountCode, l.Debit, l.Credit)));
            Assert.Empty(SalesPostingBuilder.Lines(("1110", 3m), ("1110", -3m)));
        }

        [Fact]
        public void Cost_of_sales_goes_one_way_for_goods_out_and_the_other_for_goods_back()
        {
            var sold = SalesPostingBuilder.CostOfSales("5100", "1300", 120);
            var back = SalesPostingBuilder.CostOfSales("5100", "1300", -60);
            Assert.Equal(new[] { ("5100", 120m, 0m), ("1300", 0m, 120m) }, sold.Select(l => (l.AccountCode, l.Debit, l.Credit)));
            Assert.Equal(new[] { ("5100", 0m, 60m), ("1300", 60m, 0m) }, back.Select(l => (l.AccountCode, l.Debit, l.Credit)));
        }

        [Fact]
        public void A_till_voucher_groups_income_by_account_and_vat_code_with_the_vat_as_charged()
        {
            var lines = new[]
            {
                new SalesPostingService.TillLine(CatalogItemKind.Stock, 3, 15, 100, 15),
                new SalesPostingService.TillLine(CatalogItemKind.Stock, 3, 15, 200, 30),
                new SalesPostingService.TillLine(CatalogItemKind.Stock, 4, 5, 100, 5),
                new SalesPostingService.TillLine(CatalogItemKind.Service, 3, 15, 50, 7.5m)
            };
            var v = SalesPostingService.TillDocument("POSS:1", 900, DateTime.Today, DateTime.Today, "SES-1", "Till", lines, Income);
            Assert.Equal(new[] { ("4100", 3, 300m), ("4100", 4, 100m), ("4200", 3, 50m) }, v.Lines.Select(l => (l.AccountCode, l.VatCodeId, l.NetAmount)));
            Assert.Equal(new[] { (3, 350m, 52.5m, 15m), (4, 100m, 5m, 5m) }, v.Vat.Select(x => (x.VatCodeId, x.Base, x.Amount, x.RatePercent)));
            Assert.Equal((900, "POSS:1"), (v.CustomerPartyId, v.SourceKey));
        }

        [Fact]
        public void A_code_charged_at_two_rates_is_sent_at_its_effective_rate_and_empty_lines_are_left_out()
        {
            var lines = new[]
            {
                new SalesPostingService.TillLine(CatalogItemKind.Stock, 3, 15, 100, 15),
                new SalesPostingService.TillLine(CatalogItemKind.Stock, 3, 5, 100, 5),            // flagged at the till
                new SalesPostingService.TillLine(CatalogItemKind.Stock, 4, 5, 0, 0)               // a 100% discount
            };
            var v = SalesPostingService.TillDocument("POSS:2", 900, DateTime.Today, DateTime.Today, "SES-2", "Till", lines, Income);
            var vat = Assert.Single(v.Vat);
            Assert.Equal((3, 200m, 20m, 10m), (vat.VatCodeId, vat.Base, vat.Amount, vat.RatePercent));
            Assert.Single(v.Lines);

            var bad = new[] { new SalesPostingService.TillLine(CatalogItemKind.Stock, 4, 5, 0, 1) };
            Assert.Throws<SalesDomainException>(() => SalesPostingService.TillDocument("POSS:3", 900, DateTime.Today, DateTime.Today, "SES-3", "Till", bad, Income));
        }
    }
}
