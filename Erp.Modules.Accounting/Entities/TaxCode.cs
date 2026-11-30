using Erp.Core;
using Erp.Modules.Accounting.Enums;

namespace Erp.Modules.Accounting.Entities
{
    /// <summary>
    /// A configurable tax or withholding rate and the ledger it posts to. Rates are data, never code: they change by law,
    /// and every rate shipped with the system is a placeholder to be verified by the accountant.
    /// </summary>
    public class TaxCode : BaseEntity
    {
        public int? CompanyId { get; private set; }
        public string Code { get; private set; } = string.Empty;
        public string Name { get; private set; } = string.Empty;
        public TaxKind Kind { get; private set; }
        /// <summary>Percent, e.g. 15 for 15%. Zero is valid (zero-rated).</summary>
        public decimal RatePercent { get; private set; }
        public DateTime EffectiveFrom { get; private set; }
        public DateTime? EffectiveTo { get; private set; }
        /// <summary>The payable (output VAT, TDS, VDS) or receivable (input VAT, AIT) ledger the tax line posts to. Null until mapped.</summary>
        public int? LedgerAccountId { get; private set; }
        public Account? LedgerAccount { get; private set; }
        public TaxRounding Rounding { get; private set; } = TaxRounding.Nearest;
        public string? Notes { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

        private TaxCode() { }

        public static TaxCode Create(int? companyId, string code, string name, TaxKind kind, decimal ratePercent,
            DateTime effectiveFrom, DateTime? effectiveTo, Account? ledger, TaxRounding rounding, string? notes, string? by)
        {
            var t = new TaxCode { CompanyId = companyId, CreatedBy = by };
            t.Set(code, name, kind, ratePercent, effectiveFrom, effectiveTo, ledger, rounding, notes);
            return t;
        }

        public void Update(string code, string name, TaxKind kind, decimal ratePercent, DateTime effectiveFrom, DateTime? effectiveTo,
            Account? ledger, TaxRounding rounding, string? notes, string? by)
        {
            Set(code, name, kind, ratePercent, effectiveFrom, effectiveTo, ledger, rounding, notes);
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }

        public void SetActive(bool active, string? by)
        {
            IsActive = active;
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }

        public bool IsEffectiveOn(DateTime date) => date.Date >= EffectiveFrom && (EffectiveTo is null || date.Date <= EffectiveTo);

        /// <summary>VAT is added on top of the document; the other kinds are deducted from what the party gets or pays.</summary>
        public bool IsDeduction => Kind is TaxKind.Ait or TaxKind.Tds or TaxKind.Vds;

        /// <summary>Tax on <paramref name="baseAmount"/>, rounded to 2 decimals by this code's rule.</summary>
        public decimal Compute(decimal baseAmount)
        {
            var raw = baseAmount * RatePercent / 100m;
            return Rounding switch
            {
                TaxRounding.Up => Math.Ceiling(raw * 100m) / 100m,
                TaxRounding.Down => Math.Floor(raw * 100m) / 100m,
                _ => Math.Round(raw, 2, MidpointRounding.AwayFromZero)
            };
        }

        private void Set(string code, string name, TaxKind kind, decimal ratePercent, DateTime effectiveFrom, DateTime? effectiveTo,
            Account? ledger, TaxRounding rounding, string? notes)
        {
            if (string.IsNullOrWhiteSpace(code) || code.Trim().Length > 20)
                throw new AccountingDomainException("The tax code is required (up to 20 characters).");
            if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100)
                throw new AccountingDomainException("The tax name is required (up to 100 characters).");
            if (ratePercent < 0 || ratePercent > 100)
                throw new AccountingDomainException("The rate must be between 0 and 100 percent.");
            if (decimal.Round(ratePercent, 4) != ratePercent)
                throw new AccountingDomainException("The rate supports at most 4 decimal places.");
            if (effectiveTo is { } to && to.Date < effectiveFrom.Date)
                throw new AccountingDomainException("'Effective to' cannot be before 'effective from'.");
            if (notes is { Length: > 300 }) throw new AccountingDomainException("Notes are limited to 300 characters.");
            if (ledger is not null)
            {
                if (ledger.IsGroup || !ledger.IsActive)
                    throw new AccountingDomainException($"'{ledger.Code} {ledger.Name}' cannot take postings.");
                var expected = kind is TaxKind.OutputVat or TaxKind.Tds or TaxKind.Vds ? AccountType.Liability : AccountType.Asset;
                if (ledger.AccountType != expected)
                    throw new AccountingDomainException(expected == AccountType.Liability
                        ? "A tax you owe (output VAT, TDS, VDS) must post to a liability account."
                        : "A tax you can recover (input VAT, AIT) must post to an asset account.");
            }
            Code = code.Trim().ToUpperInvariant();
            Name = name.Trim();
            Kind = kind;
            RatePercent = ratePercent;
            EffectiveFrom = effectiveFrom.Date;
            EffectiveTo = effectiveTo?.Date;
            LedgerAccountId = ledger?.Id;
            LedgerAccount = ledger;
            Rounding = rounding;
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        }
    }
}
