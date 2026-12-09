namespace Erp.Modules.Sales.Security
{
    /// <summary>Permission names; each is an authorization policy satisfied by a role claim of type <see cref="ClaimType"/>.</summary>
    public static class SalesPermissions
    {
        public const string ClaimType = "permission";

        public const string CustomerView = "Sales.Customer.View";
        public const string CustomerManage = "Sales.Customer.Manage";
        /// <summary>Customer-specific prices for service items (the only prices a service can be sold at).</summary>
        public const string PriceManage = "Sales.Price.Manage";

        public const string QuotationManage = "Sales.Quotation.Manage";
        public const string OrderView = "Sales.Order.View";
        public const string OrderManage = "Sales.Order.Manage";
        public const string OrderApprove = "Sales.Order.Approve";
        /// <summary>Lets a person approve an order they prepared themselves. Not granted to anyone by default.</summary>
        public const string SelfApprove = "Sales.Approval.Self";

        public const string DeliveryPost = "Sales.Delivery.Post";
        public const string InvoiceManage = "Sales.Invoice.Manage";
        public const string InvoicePost = "Sales.Invoice.Post";
        public const string ReceiptManage = "Sales.Receipt.Manage";
        public const string ReturnManage = "Sales.Return.Manage";
        /// <summary>A discount above the configured limit.</summary>
        public const string Discount = "Sales.Discount";
        /// <summary>Custom VAT on an invoice: another rate for the whole invoice, or a typed VAT amount.</summary>
        public const string VatOverride = "Sales.Vat.Override";
        /// <summary>Choosing the accounts and default VAT code, and sending entries to Accounting (Accounting's own permissions apply too).</summary>
        public const string PostingManage = "Sales.Posting.Manage";
        public const string ReportView = "Sales.Report.View";

        public const string PosSell = "POS.Sell";
        public const string PosSessionManage = "POS.Session.Manage";
        public const string PosReturn = "POS.Return";
        public const string PosDiscount = "POS.Discount";
        public const string PosCustomerCreate = "POS.Customer.Create";
        public const string PosTerminalManage = "POS.Terminal.Manage";

        public static readonly IReadOnlyList<string> All = new[]
        {
            CustomerView, CustomerManage, PriceManage, QuotationManage, OrderView, OrderManage, OrderApprove, SelfApprove,
            DeliveryPost, InvoiceManage, InvoicePost, ReceiptManage, ReturnManage, Discount, VatOverride, PostingManage, ReportView,
            PosSell, PosSessionManage, PosReturn, PosDiscount, PosCustomerCreate, PosTerminalManage
        };

        /// <summary>What the seeder grants Admin: everything except self-approval, which would switch maker-checker off.</summary>
        public static IEnumerable<string> AdminDefaults => All.Where(p => p != SelfApprove);
    }
}
