namespace Erp.Modules.Accounting.Enums
{
    public enum AccountType { Asset = 1, Liability = 2, Equity = 3, Income = 4, Expense = 5 }

    public enum NormalBalance { Debit = 1, Credit = 2 }

    public enum PeriodStatus { Open = 1, SoftClosed = 2, HardLocked = 3 }

    public enum VoucherType { Journal = 1, Sales = 2, Purchase = 3, Receipt = 4, Payment = 5, Contra = 6 }

    public enum VoucherStatus { Draft = 1, PendingApproval = 2, Approved = 3, Posted = 4, Rejected = 5, Reversed = 6 }
}
