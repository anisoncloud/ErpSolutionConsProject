using Erp.Modules.Sales.Entities;

namespace Erp.Modules.Sales.Services
{
    /// <summary>A credit note worked out from its invoice: lines (with their invoice line), net, VAT and VAT by code.</summary>
    public record CreditCalculation(IReadOnlyList<(int InvoiceLineId, PricedLine Line)> Lines, decimal Net, decimal Vat, IReadOnlyList<InvoiceVat> VatByCode);

    /// <summary>
    /// Credits part of an invoice at the invoice's own prices and VAT (pure, tested on its own). Everything is shared on what is credited so
    /// far, so the credit notes of an invoice always add up to it exactly when all of it is credited:
    /// <list type="bullet">
    /// <item>A line's net, discount and VAT: the share of the line's for the quantity credited so far, minus what earlier notes took.</item>
    /// <item>VAT by code: the share of the VAT the invoice charged under that code (custom VAT included) for the base credited so far, at the
    /// rate the invoice charged. The note's VAT is the sum by code, so it reverses exactly what went to Accounting.</item>
    /// </list>
    /// <see cref="SalesInvoiceLine.CreditedQuantity"/> must hold what approved notes credited before this one.
    /// </summary>
    public static class CreditCalculator
    {
        public static CreditCalculation Calculate(SalesInvoice invoice, IReadOnlyDictionary<int, decimal> quantities)
        {
            if (quantities.Keys.Any(id => invoice.Lines.All(l => l.Id != id))) throw new SalesDomainException("A line is not on this invoice.");
            var chosen = invoice.Lines.Where(l => quantities.TryGetValue(l.Id, out var q) && q != 0).OrderBy(l => l.Id).ToList();
            if (chosen.Count == 0) throw new SalesDomainException("Enter a quantity on at least one line.");

            var lines = new List<(int, PricedLine)>();
            foreach (var l in chosen)
            {
                var q = quantities[l.Id];
                if (q < 0) throw new SalesDomainException("A quantity cannot be negative.");
                if (q > l.Quantity - l.CreditedQuantity)
                    throw new SalesDomainException($"Only {l.Quantity - l.CreditedQuantity:0.####} of {l.ProductCode} is invoiced and not credited yet.");
                decimal Part(decimal amount) => Share(amount, l.CreditedQuantity + q, l.Quantity) - Share(amount, l.CreditedQuantity, l.Quantity);
                var net = Part(l.Net);
                var vat = Part(l.Vat);
                lines.Add((l.Id, new PricedLine(l.ProductId, l.ProductCode, l.ProductName, l.UnitCode, l.Kind, q, l.UnitPrice, l.PriceIncludesVat,
                    Part(l.Discount), l.VatCodeId, l.VatRatePercent, l.CustomerPriceId, net, vat, net + vat)));
            }

            var byCode = new List<InvoiceVat>();
            foreach (var code in lines.GroupBy(x => x.Item2.VatCodeId))
            {
                var charged = invoice.VatLines.FirstOrDefault(v => v.VatCodeId == code.Key)
                              ?? throw new SalesDomainException("The invoice has no VAT recorded for one of its lines' codes.");
                var codeLines = invoice.Lines.Where(l => l.VatCodeId == code.Key).ToList();
                var before = codeLines.Sum(l => Share(l.Net, l.CreditedQuantity, l.Quantity));
                var now = before + code.Sum(x => x.Item2.Net);
                var fully = codeLines.All(l => l.CreditedQuantity + quantities.GetValueOrDefault(l.Id) >= l.Quantity);
                var amount = (fully ? charged.Amount : Share(charged.Amount, now, charged.Base)) - Share(charged.Amount, before, charged.Base);
                byCode.Add(new InvoiceVat(code.Key, charged.RatePercent, code.Sum(x => x.Item2.Net), amount));
            }
            var totalNet = lines.Sum(x => x.Item2.Net);
            return new CreditCalculation(lines, totalNet, byCode.Sum(v => v.Amount), byCode.OrderBy(v => v.VatCodeId).ToList());
        }

        private static decimal Share(decimal amount, decimal part, decimal whole) =>
            whole == 0 || part >= whole ? amount : VatCalculator.Money(amount * part / whole);
    }
}
