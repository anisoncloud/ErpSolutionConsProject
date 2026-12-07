using Erp.Modules.Sales.Entities;

namespace Erp.Modules.Sales.Services
{
    public enum VatRounding
    {
        /// <summary>VAT rounded on each line, so a VAT-inclusive receipt adds up to the shelf prices exactly (POS).</summary>
        PerLine = 1,
        /// <summary>VAT rounded once per rate on the invoice, then shared back to the lines (back office).</summary>
        PerRate = 2
    }

    /// <summary>One line to price. <see cref="UnitPrice"/> includes VAT when <see cref="PriceIncludesVat"/>; the discount is on the same basis.</summary>
    public record VatLineInput(decimal Quantity, decimal UnitPrice, bool PriceIncludesVat, decimal RatePercent, decimal Discount = 0);

    public record VatLineResult(decimal Net, decimal Vat, decimal Total, decimal RatePercent);

    public record VatRateSummary(decimal RatePercent, decimal Net, decimal Vat);

    /// <summary>
    /// Custom VAT for the whole invoice: either one rate for every line, or a typed VAT amount. With a typed amount every line keeps
    /// its net amount and the total becomes net + the typed VAT.
    /// </summary>
    public record VatOverride(decimal? RatePercent, decimal? Amount)
    {
        public static VatOverride Rate(decimal ratePercent) => new(ratePercent, null);
        public static VatOverride Typed(decimal amount) => new(null, amount);
    }

    /// <summary>
    /// <see cref="CalculatedVat"/> is what the rates give; <see cref="Vat"/> is what is charged (different only with a typed amount).
    /// <see cref="Net"/> + <see cref="Vat"/> = <see cref="Total"/> always.
    /// </summary>
    public record VatResult(IReadOnlyList<VatLineResult> Lines, IReadOnlyList<VatRateSummary> ByRate, decimal Net, decimal CalculatedVat,
        decimal Vat, decimal Total, bool Overridden);

    /// <summary>
    /// Net, VAT and total of a sale. Pure: no I/O, so it is the one place the rules live and are tested.
    /// <list type="bullet">
    /// <item>Before VAT: net = qty × price − discount; VAT = net × rate.</item>
    /// <item>Including VAT: total = qty × price − discount; VAT = total × rate ÷ (100 + rate); net = total − VAT.</item>
    /// </list>
    /// Money is rounded to 2 decimals, half away from zero.
    /// </summary>
    public static class VatCalculator
    {
        public static VatResult Calculate(IReadOnlyList<VatLineInput> lines, VatRounding rounding, VatOverride? custom = null)
        {
            if (lines.Count == 0) throw new SalesDomainException("Add at least one line.");
            foreach (var l in lines) Check(l);
            if (custom is { RatePercent: not null, Amount: not null }) throw new SalesDomainException("Give either a VAT rate or a VAT amount, not both.");
            if (custom?.RatePercent is decimal r) CheckRate(r);
            if (custom?.Amount is < 0) throw new SalesDomainException("The VAT amount cannot be negative.");

            // A custom rate replaces every line's rate before anything is calculated.
            var input = custom?.RatePercent is decimal rate ? lines.Select(l => l with { RatePercent = rate }).ToList() : lines.ToList();
            var results = rounding == VatRounding.PerLine ? PerLine(input) : PerRate(input);

            var byRate = results.GroupBy(x => x.RatePercent).OrderBy(g => g.Key)
                .Select(g => new VatRateSummary(g.Key, g.Sum(x => x.Net), g.Sum(x => x.Vat))).ToList();
            var net = results.Sum(x => x.Net);
            var calculated = results.Sum(x => x.Vat);
            var vat = custom?.Amount is decimal typed ? Money(typed) : calculated;
            return new VatResult(results, byRate, net, calculated, vat, net + vat, custom is not null);
        }

        private static List<VatLineResult> PerLine(List<VatLineInput> lines) => lines.Select(l =>
        {
            var amount = Amount(l);
            if (l.PriceIncludesVat)
            {
                var vat = Money(amount * l.RatePercent / (100 + l.RatePercent));
                return new VatLineResult(amount - vat, vat, amount, l.RatePercent);
            }
            var lineVat = Money(amount * l.RatePercent / 100);
            return new VatLineResult(amount, lineVat, amount + lineVat, l.RatePercent);
        }).ToList();

        private static List<VatLineResult> PerRate(List<VatLineInput> lines)
        {
            var results = new VatLineResult[lines.Count];
            foreach (var group in lines.Select((l, i) => (l, i)).GroupBy(x => x.l.RatePercent))
            {
                var rate = group.Key;
                // Unrounded VAT per line, the rounded total for the rate, and the rounding difference given to the largest line.
                var exact = group.Select(x => (x.i, x.l, Amount: Amount(x.l),
                    Vat: x.l.PriceIncludesVat ? Amount(x.l) * rate / (100 + rate) : Amount(x.l) * rate / 100)).ToList();
                var groupVat = Money(exact.Sum(x => x.Vat));
                var lineVats = exact.Select(x => Money(x.Vat)).ToArray();
                var diff = groupVat - lineVats.Sum();
                if (diff != 0)
                {
                    var largest = exact.Select((x, k) => (x.Amount, k)).OrderByDescending(x => x.Amount).First().k;
                    lineVats[largest] += diff;
                }
                for (var k = 0; k < exact.Count; k++)
                {
                    var (i, l, amount, _) = exact[k];
                    results[i] = l.PriceIncludesVat
                        ? new VatLineResult(amount - lineVats[k], lineVats[k], amount, rate)
                        : new VatLineResult(amount, lineVats[k], amount + lineVats[k], rate);
                }
            }
            return results.ToList();
        }

        /// <summary>Quantity × price − discount, on the line's own basis (before or including VAT).</summary>
        private static decimal Amount(VatLineInput l) => Money(l.Quantity * l.UnitPrice) - Money(l.Discount);

        private static void Check(VatLineInput l)
        {
            if (l.Quantity <= 0) throw new SalesDomainException("The quantity must be greater than zero.");
            if (l.UnitPrice < 0) throw new SalesDomainException("The price cannot be negative.");
            if (l.Discount < 0) throw new SalesDomainException("The discount cannot be negative.");
            if (Money(l.Discount) > Money(l.Quantity * l.UnitPrice)) throw new SalesDomainException("The discount cannot be more than the line amount.");
            CheckRate(l.RatePercent);
        }

        private static void CheckRate(decimal rate)
        {
            if (rate is < 0 or > 100) throw new SalesDomainException("A VAT rate must be between 0 and 100 percent.");
        }

        public static decimal Money(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
    }
}
