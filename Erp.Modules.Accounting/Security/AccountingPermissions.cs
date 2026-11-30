namespace Erp.Modules.Accounting.Security
{
    /// <summary>
    /// Permission names. Each one is registered as an authorization policy and satisfied by a role claim
    /// of type <see cref="ClaimType"/> whose value equals the permission name.
    /// </summary>
    public static class AccountingPermissions
    {
        public const string ClaimType = "permission";

        public const string AccountView = "Accounting.Account.View";
        public const string AccountManage = "Accounting.Account.Manage";
        public const string PeriodView = "Accounting.Period.View";
        public const string PeriodManage = "Accounting.Period.Manage";
        public const string PeriodReopen = "Accounting.Period.Reopen";
        public const string VoucherView = "Accounting.Voucher.View";
        public const string VoucherCreate = "Accounting.Voucher.Create";
        public const string VoucherEdit = "Accounting.Voucher.Edit";
        public const string VoucherApprove = "Accounting.Voucher.Approve";
        public const string VoucherSelfApprove = "Accounting.Voucher.SelfApprove";
        public const string VoucherPost = "Accounting.Voucher.Post";
        public const string VoucherReverse = "Accounting.Voucher.Reverse";
        public const string ReportView = "Accounting.Report.View";
        public const string TaxView = "Accounting.Tax.View";
        public const string TaxManage = "Accounting.Tax.Manage";
        public const string BankView = "Accounting.Bank.View";
        public const string BankManage = "Accounting.Bank.Manage";
        public const string BankReconcile = "Accounting.Bank.Reconcile";
        public const string YearClose = "Accounting.Year.Close";
        public const string AuditView = "Accounting.Audit.View";

        public static readonly IReadOnlyList<string> All = new[]
        {
            AccountView, AccountManage, PeriodView, PeriodManage, PeriodReopen,
            VoucherView, VoucherCreate, VoucherEdit, VoucherApprove, VoucherSelfApprove,
            VoucherPost, VoucherReverse, ReportView, AuditView, TaxView, TaxManage, BankView, BankManage, BankReconcile, YearClose
        };
    }
}
