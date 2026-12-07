using Erp.Core;

namespace Erp.Modules.Sales.Entities
{
    /// <summary>
    /// One row: the accounts sales post to and the default VAT code. Account codes are Accounting's, checked against
    /// <c>ISalesAccountingGateway</c> when saved. The inventory side of cost of goods sold comes from Purchase &amp; Inventory's
    /// own settings (slice 5), so the two modules cannot disagree on it.
    /// </summary>
    public class SalesSettings : BaseEntity
    {
        /// <summary>Income from goods (stock products).</summary>
        public string ProductIncomeAccount { get; set; } = string.Empty;
        /// <summary>Income from service items.</summary>
        public string ServiceIncomeAccount { get; set; } = string.Empty;
        /// <summary>Cost of goods sold (expense), debited when stock leaves for a sale.</summary>
        public string CostOfSalesAccount { get; set; } = string.Empty;
        /// <summary>Optional. Empty: discounts reduce income directly. Set: discounts are shown on their own (contra-income or expense).</summary>
        public string SalesDiscountAccount { get; set; } = string.Empty;
        /// <summary>Differences found when a POS session's cash is counted.</summary>
        public string CashOverShortAccount { get; set; } = string.Empty;
        /// <summary>Accounting tax code (output VAT) used for a line whose product has no VAT code of its own.</summary>
        public int? DefaultVatCodeId { get; set; }

        public void Validate()
        {
            var required = new[] { ProductIncomeAccount, ServiceIncomeAccount, CostOfSalesAccount, CashOverShortAccount };
            if (required.Any(string.IsNullOrWhiteSpace)) throw new SalesDomainException("Choose every account (the discount account is optional).");
            if (DefaultVatCodeId is null) throw new SalesDomainException("Choose the default VAT code.");

            var income = new[] { ProductIncomeAccount, ServiceIncomeAccount };
            if (income.Contains(CostOfSalesAccount, StringComparer.OrdinalIgnoreCase))
                throw new SalesDomainException("The cost of goods sold account cannot also be an income account.");
            if (income.Append(CostOfSalesAccount).Contains(CashOverShortAccount, StringComparer.OrdinalIgnoreCase))
                throw new SalesDomainException("The cash over/short account must be an account of its own.");
            if (!string.IsNullOrWhiteSpace(SalesDiscountAccount)
                && new[] { CostOfSalesAccount, CashOverShortAccount }.Contains(SalesDiscountAccount, StringComparer.OrdinalIgnoreCase))
                throw new SalesDomainException("The discount account cannot be the cost of goods sold or the cash over/short account.");
        }
    }

    /// <summary>Gap-free numbers per document type and year (year 0 for running master-data codes), as in Purchase &amp; Inventory.</summary>
    public class SalesSequence : BaseEntity
    {
        public string Key { get; set; } = string.Empty;
        public int Year { get; set; }
        public int LastNumber { get; set; }
        public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    }
}
