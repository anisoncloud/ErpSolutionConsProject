namespace Erp.Modules.PurchaseInventory.Security
{
    /// <summary>Permission names; each is an authorization policy satisfied by a role claim of type <see cref="ClaimType"/>.</summary>
    public static class PurchaseInventoryPermissions
    {
        public const string ClaimType = "permission";

        public const string ProductView = "PI.Product.View";
        public const string ProductManage = "PI.Product.Manage";

        /// <summary>The supplier directory (prospects and suppliers, with their contacts).</summary>
        public const string SupplierView = "PI.Supplier.View";
        public const string SupplierManage = "PI.Supplier.Manage";

        public const string RfqView = "PI.Rfq.View";
        public const string RfqManage = "PI.Rfq.Manage";
        /// <summary>Selecting the winning quotation. Kept apart from RfqManage so the person who runs the RFQ need not be the one who decides.</summary>
        public const string RfqAward = "PI.Rfq.Award";

        public const string PrView = "PI.Requisition.View";
        public const string PrManage = "PI.Requisition.Manage";
        public const string PrApprove = "PI.Requisition.Approve";
        public const string PoView = "PI.Order.View";
        public const string PoManage = "PI.Order.Manage";
        public const string PoApprove = "PI.Order.Approve";
        /// <summary>Lets a person approve a requisition or order they prepared themselves. Not granted to anyone by default.</summary>
        public const string SelfApprove = "PI.Approval.Self";

        public const string WarehouseManage = "PI.Warehouse.Manage";
        public const string ReceiptView = "PI.Receipt.View";
        public const string ReceiptManage = "PI.Receipt.Manage";
        public const string ReceiptInspect = "PI.Receipt.Inspect";
        /// <summary>Posting a receipt into stock, and reversing one.</summary>
        public const string ReceiptPost = "PI.Receipt.Post";
        public const string StockView = "PI.Stock.View";

        public const string IssueView = "PI.Issue.View";
        public const string IssueManage = "PI.Issue.Manage";
        /// <summary>Posting an issue out of stock, and reversing one.</summary>
        public const string IssuePost = "PI.Issue.Post";
        public const string AdjustmentView = "PI.Adjustment.View";
        public const string AdjustmentManage = "PI.Adjustment.Manage";
        public const string AdjustmentApprove = "PI.Adjustment.Approve";

        /// <summary>Goods bought and received in one step (site buying, cash purchases).</summary>
        public const string DirectPurchaseView = "PI.DirectPurchase.View";
        public const string DirectPurchaseManage = "PI.DirectPurchase.Manage";
        /// <summary>Posting a direct purchase into stock, and reversing one.</summary>
        public const string DirectPurchasePost = "PI.DirectPurchase.Post";

        public const string InvoiceView = "PI.Invoice.View";
        public const string InvoiceManage = "PI.Invoice.Manage";
        public const string InvoiceApproveMismatch = "PI.Invoice.ApproveMismatch";
        /// <summary>Choosing the posting accounts and sending entries to Accounting (Accounting's own permissions apply too).</summary>
        public const string PostingManage = "PI.Posting.Manage";

        public static readonly IReadOnlyList<string> All = new[]
        {
            ProductView, ProductManage, SupplierView, SupplierManage, RfqView, RfqManage, RfqAward,
            PrView, PrManage, PrApprove, PoView, PoManage, PoApprove, SelfApprove,
            WarehouseManage, ReceiptView, ReceiptManage, ReceiptInspect, ReceiptPost, StockView,
            IssueView, IssueManage, IssuePost, AdjustmentView, AdjustmentManage, AdjustmentApprove,
            DirectPurchaseView, DirectPurchaseManage, DirectPurchasePost,
            InvoiceView, InvoiceManage, InvoiceApproveMismatch, PostingManage
        };

        /// <summary>What the seeder grants Admin: everything except self-approval, which would switch maker-checker off.</summary>
        public static IEnumerable<string> AdminDefaults => All.Where(p => p != SelfApprove);
    }
}
