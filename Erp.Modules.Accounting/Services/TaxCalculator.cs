using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;

namespace Erp.Modules.Accounting.Services
{
    /// <summary>
    /// Which taxes apply to which document. Kept behind an interface so another jurisdiction can supply its own rules.
    /// </summary>
    public interface ITaxPolicy
    {
        string Name { get; }
        /// <summary>Tax kinds that may appear on this document type (empty = the document carries no tax).</summary>
        IReadOnlyList<TaxKind> AllowedKinds(VoucherType type);
    }

    /// <summary>
    /// Bangladesh: sales carry output VAT and may suffer AIT; purchases carry input VAT and may have TDS/VDS deducted.
    /// ASSUMPTION TO VERIFY WITH AN ACCOUNTANT: this models the mechanics only (which side each tax posts to). Rates,
    /// thresholds, who must deduct and Mushak formats are configuration/professional judgement, not encoded here.
    /// </summary>
    public class BangladeshTaxPolicy : ITaxPolicy
    {
        public string Name => "Bangladesh (NBR) - verify rules with your accountant";

        public IReadOnlyList<TaxKind> AllowedKinds(VoucherType type) => type switch
        {
            VoucherType.Sales or VoucherType.SalesCreditNote => new[] { TaxKind.OutputVat, TaxKind.Ait },
            VoucherType.Purchase or VoucherType.PurchaseDebitNote => new[] { TaxKind.InputVat, TaxKind.Tds, TaxKind.Vds },
            _ => Array.Empty<TaxKind>()
        };
    }

    /// <summary>One computed tax line, ready to become a voucher line.</summary>
    public record TaxResult(TaxCode Code, decimal Base, decimal Amount);

    /// <summary>
    /// Works out the tax lines of a customer/supplier document. VAT is charged per counter line and added to the party's
    /// amount; a withholding (AIT/TDS/VDS) is computed once on the whole net amount and deducted from it.
    /// </summary>
    public static class TaxCalculator
    {
        public static IReadOnlyList<TaxResult> Compute(ITaxPolicy policy, VoucherType type, DateTime date,
            IReadOnlyList<(decimal Amount, TaxCode? Vat)> lines, TaxCode? withholding)
        {
            var allowed = policy.AllowedKinds(type);
            var results = new List<TaxResult>();

            foreach (var group in lines.Where(l => l.Vat != null).GroupBy(l => l.Vat!))
            {
                Check(group.Key, allowed, type, date, vatExpected: true);
                var amount = group.Sum(l => group.Key.Compute(l.Amount)); // per line, so a printed invoice always adds up
                results.Add(new TaxResult(group.Key, group.Sum(l => l.Amount), amount));
            }

            if (withholding != null)
            {
                Check(withholding, allowed, type, date, vatExpected: false);
                var net = lines.Sum(l => l.Amount);
                results.Add(new TaxResult(withholding, net, withholding.Compute(net)));
            }
            return results;
        }

        private static void Check(TaxCode code, IReadOnlyList<TaxKind> allowed, VoucherType type, DateTime date, bool vatExpected)
        {
            if (!code.IsActive) throw new AccountingDomainException($"Tax code {code.Code} is inactive.");
            if (code.IsDeduction == vatExpected)
                throw new AccountingDomainException(vatExpected
                    ? $"{code.Code} is a deduction; choose a VAT code for the line."
                    : $"{code.Code} is VAT; choose a withholding code (AIT/TDS/VDS) for the deduction.");
            if (!allowed.Contains(code.Kind))
                throw new AccountingDomainException($"{code.Code} ({code.Kind}) cannot be used on a {type} document.");
            if (!code.IsEffectiveOn(date))
                throw new AccountingDomainException($"{code.Code} is not effective on {date:dd-MMM-yyyy}.");
            if (code.LedgerAccountId is null)
                throw new AccountingDomainException($"{code.Code} has no ledger account yet. Map it on the tax code screen.");
        }
    }
}
