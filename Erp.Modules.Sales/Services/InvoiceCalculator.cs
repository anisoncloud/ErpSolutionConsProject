using Erp.Modules.Sales.Entities;

namespace Erp.Modules.Sales.Services
{
    /// <summary>The VAT an invoice charged under one code.</summary>
    public record InvoiceVat(int VatCodeId, decimal RatePercent, decimal Base, decimal Amount);

    /// <summary>An invoice worked out from its order: the lines (with their order line), the totals, the custom VAT in force and VAT by code.</summary>
    public record InvoiceCalculation(IReadOnlyList<(int OrderLineId, PricedLine Line)> Lines, VatResult Totals, VatOverride? Custom,
        IReadOnlyList<InvoiceVat> VatByCode);

    /// <summary>
    /// Prices an invoice for part of an order, as approved. Pure, so the rules are tested on their own.
    /// <list type="bullet">
    /// <item>Each line keeps the order line's price, VAT code and rate. A part of a line takes its share of the line's discount, worked out
    /// on what is invoiced so far, so the invoices of a line always add up to the line's discount exactly.</item>
    /// <item>VAT is rounded per rate, like the order. A custom rate on the order applies to every invoice.</item>
    /// <item>A typed VAT amount on the order is shared by net: each invoice takes the share of the net invoiced so far, and the invoice
    /// that completes the order takes what is left, so the invoices add up to the typed amount.</item>
    /// <item>VAT by code adds up to the invoice's VAT; a typed amount is spread over the codes by their calculated VAT (by net when none).</item>
    /// </list>
    /// </summary>
    public static class InvoiceCalculator
    {
        /// <param name="order">The order with its lines (their invoiced quantities before this invoice).</param>
        /// <param name="quantities">Order line id → quantity to invoice (zeros left out).</param>
        /// <param name="previous">Net and VAT of the order's invoices already posted.</param>
        public static InvoiceCalculation Calculate(SalesOrder order, IReadOnlyDictionary<int, decimal> quantities, (decimal Net, decimal Vat) previous)
        {
            var chosen = order.Lines.Where(l => quantities.TryGetValue(l.Id, out var q) && q != 0).OrderBy(l => l.Id).ToList();
            if (chosen.Count == 0) throw new SalesDomainException("Enter a quantity on at least one line.");
            if (quantities.Keys.Any(id => order.Lines.All(l => l.Id != id))) throw new SalesDomainException("A line is not on this order.");

            var inputs = new List<(SalesOrderLine Line, decimal Quantity, decimal Discount)>();
            foreach (var l in chosen)
            {
                var q = quantities[l.Id];
                if (q < 0) throw new SalesDomainException("A quantity cannot be negative.");
                var open = SalesOrder.Invoiceable(l);
                if (q > open)
                    throw new SalesDomainException(l.Kind == Core.Contracts.Inventory.CatalogItemKind.Service
                        ? $"Only {open:0.####} of {l.ProductCode} is still to invoice."
                        : $"Only {open:0.####} of {l.ProductCode} is delivered and not invoiced yet.");
                var discount = Share(l.Discount, l.InvoicedQuantity + q, l.Quantity) - Share(l.Discount, l.InvoicedQuantity, l.Quantity);
                inputs.Add((l, q, discount));
            }

            var vatLines = inputs.Select(x => new VatLineInput(x.Quantity, x.Line.UnitPrice, x.Line.PriceIncludesVat, x.Line.VatRatePercent, x.Discount)).ToList();
            var orderCustom = order.CurrentOverride;
            VatOverride? custom = orderCustom;
            if (orderCustom?.Amount is decimal typed)
            {
                var net = VatCalculator.Calculate(vatLines, VatRounding.PerRate).Net;
                var completes = order.Lines.All(l => l.InvoicedQuantity + (quantities.TryGetValue(l.Id, out var q) ? q : 0) >= l.Quantity);
                var share = completes || order.Net == 0
                    ? typed - previous.Vat
                    : VatCalculator.Money(typed * Math.Min(1, (previous.Net + net) / order.Net)) - previous.Vat;
                custom = VatOverride.Typed(Math.Max(0, share));
            }
            var totals = VatCalculator.Calculate(vatLines, VatRounding.PerRate, custom);

            var lines = inputs.Select((x, i) =>
            {
                var r = totals.Lines[i];
                var l = x.Line;
                return (l.Id, new PricedLine(l.ProductId, l.ProductCode, l.ProductName, l.UnitCode, l.Kind, x.Quantity, l.UnitPrice, l.PriceIncludesVat,
                    x.Discount, l.VatCodeId, l.VatRatePercent, l.CustomerPriceId, r.Net, r.Vat, r.Total));
            }).ToList();

            return new InvoiceCalculation(lines, totals, custom, ByCode(lines.Select(x => x.Item2).ToList(), totals, custom));
        }

        private static decimal Share(decimal amount, decimal part, decimal whole) =>
            whole == 0 || part >= whole ? amount : VatCalculator.Money(amount * part / whole);

        private static List<InvoiceVat> ByCode(IReadOnlyList<PricedLine> lines, VatResult totals, VatOverride? custom)
        {
            var groups = lines.GroupBy(l => l.VatCodeId).OrderBy(g => g.Key)
                .Select(g => (Code: g.Key, Base: g.Sum(l => l.Net), Calculated: g.Sum(l => l.Vat), Rate: custom?.RatePercent ?? g.First().VatRatePercent))
                .ToList();
            if (custom?.Amount is null)
                return groups.Select(g => new InvoiceVat(g.Code, g.Rate, g.Base, g.Calculated)).ToList();

            // A typed amount: spread over the codes, the rounding difference to the largest share.
            var vat = totals.Vat;
            var weights = groups.Sum(g => g.Calculated) > 0 ? groups.Select(g => g.Calculated).ToList() : groups.Select(g => g.Base).ToList();
            var whole = weights.Sum();
            var amounts = weights.Select(w => whole == 0 ? 0 : VatCalculator.Money(vat * w / whole)).ToArray();
            if (amounts.Length > 0)
            {
                var largest = weights.Select((w, i) => (w, i)).OrderByDescending(x => x.w).First().i;
                amounts[largest] += vat - amounts.Sum();
            }
            return groups.Select((g, i) => new InvoiceVat(g.Code, g.Base == 0 ? 0 : Math.Round(amounts[i] * 100 / g.Base, 4, MidpointRounding.AwayFromZero),
                g.Base, amounts[i])).ToList();
        }
    }
}
