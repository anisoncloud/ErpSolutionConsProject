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
        /// <summary>A line discount above this percentage of the line needs <c>Sales.Discount</c>.</summary>
        public decimal DiscountLimitPercent { get; set; } = 5;
        /// <summary>What approving an order beyond the customer's credit limit does.</summary>
        public CreditLimitAction CreditLimitAction { get; set; } = CreditLimitAction.Block;
        /// <summary>Default validity of a new quotation, in days.</summary>
        public int QuotationValidDays { get; set; } = 30;
        /// <summary>A POS line charged more than this away from the server's price (with VAT, for the whole quantity) is flagged for review.</summary>
        public decimal PosPriceTolerance { get; set; } = 0.01m;
        /// <summary>Accounting customer the till's cash sales are invoiced to, one sales voucher per closed session (the walk-in customer itself is never promoted).</summary>
        public int? PosWalkInPartyId { get; set; }
        /// <summary>Accounting cash/bank accounts the till's takings go into, per payment method.</summary>
        public string PosCashAccount { get; set; } = string.Empty;
        public string PosCardAccount { get; set; } = string.Empty;
        public string PosWalletAccount { get; set; } = string.Empty;
        /// <summary>Printed at the top of a till receipt (shop name, address, BIN), and at the bottom.</summary>
        public string? ReceiptHeader { get; set; }
        public string? ReceiptFooter { get; set; }

        /// <summary>The account a payment method's takings go into (credit has none).</summary>
        public string? PosAccount(PosPaymentMethod m) => m switch
        {
            PosPaymentMethod.Cash => PosCashAccount, PosPaymentMethod.Card => PosCardAccount, PosPaymentMethod.MobileWallet => PosWalletAccount, _ => null
        };

        public void Validate()
        {
            if (DiscountLimitPercent is < 0 or > 100) throw new SalesDomainException("The discount limit must be between 0 and 100 percent.");
            if (QuotationValidDays is < 1 or > 365) throw new SalesDomainException("A quotation must be valid for 1 to 365 days.");
            if (PosPriceTolerance is < 0 or > 1000) throw new SalesDomainException("The POS price tolerance must be between 0 and 1,000.");
            if ((ReceiptHeader?.Length ?? 0) > 500 || (ReceiptFooter?.Length ?? 0) > 500) throw new SalesDomainException("The receipt header and footer can be up to 500 characters each.");
            if (!Enum.IsDefined(CreditLimitAction)) throw new SalesDomainException("Choose what happens beyond the credit limit.");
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

    public enum CreditLimitAction
    {
        /// <summary>The order is approved and the approver is told it is over the limit.</summary>
        Warn = 1,
        /// <summary>The order is not approved.</summary>
        Block = 2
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
