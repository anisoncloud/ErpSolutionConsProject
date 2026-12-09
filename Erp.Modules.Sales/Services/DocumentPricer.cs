using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Repositories;
using Erp.Modules.Sales.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Sales.Services
{
    /// <summary>
    /// Turns entered lines into priced lines and totals, the same way for every back-office document:
    /// a saved line keeps its price (unless prices are refreshed or the item changed); a new line is priced now; VAT is rounded per rate;
    /// discounts beyond the limit and custom VAT need their permissions.
    /// </summary>
    internal class DocumentPricer
    {
        private readonly ISalesUnitOfWork _uow;
        private readonly ISalesUserContext _user;
        private readonly IPricingService _pricing;

        public DocumentPricer(ISalesUnitOfWork uow, ISalesUserContext user, IPricingService pricing)
        {
            _uow = uow;
            _user = user;
            _pricing = pricing;
        }

        /// <summary>A named, active customer: the walk-in customer buys only at the POS.</summary>
        public async Task<Customer> CustomerAsync(int customerId)
        {
            var c = await _uow.Customers.Query().AsNoTracking().FirstOrDefaultAsync(x => x.Id == customerId && !x.IsDeleted)
                    ?? throw new SalesDomainException("Choose a customer.");
            if (c.IsWalkIn) throw new SalesDomainException("The walk-in customer buys at the point of sale. Choose or add a named customer.");
            if (!c.IsActive) throw new SalesDomainException($"{c.Name} is inactive.");
            return c;
        }

        public async Task<(List<PricedLine> Lines, VatResult Totals, VatOverride? Custom)> PriceAsync(
            DocumentEditDto dto, int customerId, DateTime date, IReadOnlyDictionary<int, PricedLine> saved, VatOverride? savedOverride)
        {
            var input = dto.Lines.Where(l => l.ProductId != 0).ToList();
            if (input.Count == 0) throw new SalesDomainException("Add at least one item.");
            if (input.Select(l => l.ProductId).Distinct().Count() != input.Count) throw new SalesDomainException("An item can appear only once on a document.");

            var settings = await _uow.SalesSettings.Query().AsNoTracking().FirstOrDefaultAsync() ?? new SalesSettings();
            var bases = new List<PricedLine>();
            foreach (var l in input)
            {
                if (l.Quantity <= 0) throw new SalesDomainException("Every quantity must be greater than zero.");
                PricedLine basis;
                if (!dto.RefreshPrices && saved.TryGetValue(l.LineId, out var kept) && kept.ProductId == l.ProductId) basis = kept;
                else
                {
                    var p = await _pricing.PriceAsync(customerId, l.ProductId, date);
                    basis = new PricedLine(p.ProductId, p.ProductCode, p.ProductName, p.UnitCode, p.Kind, 0, p.UnitPrice, p.PriceIncludesVat, 0,
                        p.VatCodeId, p.VatRatePercent, p.CustomerPriceId, 0, 0, 0);
                }
                var gross = VatCalculator.Money(l.Quantity * basis.UnitPrice);
                if (l.Discount > 0 && gross > 0 && l.Discount * 100 / gross > settings.DiscountLimitPercent
                    && !_user.HasPermission(SalesPermissions.Discount))
                    throw new SalesDomainException($"The discount on {basis.ProductCode} is above {settings.DiscountLimitPercent:0.##}% and needs the discount permission.");
                bases.Add(basis with { Quantity = l.Quantity, Discount = VatCalculator.Money(l.Discount) });
            }

            VatOverride? custom = dto.VatOverrideRate is not null || dto.VatOverrideAmount is not null
                ? new VatOverride(dto.VatOverrideRate, dto.VatOverrideAmount) : null;
            // Changing (or keeping a changed) VAT needs the permission only when it differs from what was saved.
            if (custom is not null && custom != savedOverride && !_user.HasPermission(SalesPermissions.VatOverride))
                throw new SalesDomainException("You do not have permission to change the VAT.");

            var totals = VatCalculator.Calculate(
                bases.Select(b => new VatLineInput(b.Quantity, b.UnitPrice, b.PriceIncludesVat, b.VatRatePercent, b.Discount)).ToList(),
                VatRounding.PerRate, custom);
            // A line keeps its own VAT rate even under a custom rate, so removing the custom VAT later restores it.
            var lines = bases.Select((b, i) => b with { Net = totals.Lines[i].Net, Vat = totals.Lines[i].Vat, Total = totals.Lines[i].Total }).ToList();
            return (lines, totals, custom);
        }
    }
}
