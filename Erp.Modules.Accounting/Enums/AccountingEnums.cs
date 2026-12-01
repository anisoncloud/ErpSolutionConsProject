namespace Erp.Modules.Accounting.Enums
{
    public enum AccountType { Asset = 1, Liability = 2, Equity = 3, Income = 4, Expense = 5 }

    public enum NormalBalance { Debit = 1, Credit = 2 }

    public enum PeriodStatus { Open = 1, SoftClosed = 2, HardLocked = 3 }

    public enum VoucherType
    {
        Journal = 1, Sales = 2, Purchase = 3, Receipt = 4, Payment = 5, Contra = 6,
        /// <summary>Reduces what a customer owes (returns, discounts): Dr income, Cr receivable.</summary>
        SalesCreditNote = 7,
        /// <summary>Reduces what we owe a supplier (returns): Dr payable, Cr expense.</summary>
        PurchaseDebitNote = 8
    }

    public enum PartyKind { Customer = 1, Supplier = 2 }

    /// <summary>What a tax code does. VAT is added to the document; the others are deducted from what the party is paid or pays.</summary>
    public enum TaxKind
    {
        /// <summary>VAT charged on sales (liability).</summary>
        OutputVat = 1,
        /// <summary>VAT paid on purchases (asset, claimable).</summary>
        InputVat = 2,
        /// <summary>Advance income tax withheld from us by a customer (asset).</summary>
        Ait = 3,
        /// <summary>Tax deducted at source from a supplier payment (liability).</summary>
        Tds = 4,
        /// <summary>VAT deducted at source from a supplier payment (liability).</summary>
        Vds = 5
    }

    public enum TaxRounding { Nearest = 1, Up = 2, Down = 3 }

    public enum ChequeDirection { Issued = 1, Received = 2 }

    /// <summary>Issued = outstanding (not yet presented/cleared); post-dated cheques are Issued with a future date.</summary>
    public enum ChequeStatus { Issued = 1, Cleared = 2, Bounced = 3, Cancelled = 4 }

    public enum ItemStatus { Open = 1, PartiallyPaid = 2, Paid = 3, Overdue = 4 }

    public enum VoucherStatus { Draft = 1, PendingApproval = 2, Approved = 3, Posted = 4, Rejected = 5, Reversed = 6 }
}
