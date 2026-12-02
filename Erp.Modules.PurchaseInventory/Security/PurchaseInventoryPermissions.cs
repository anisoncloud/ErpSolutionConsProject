namespace Erp.Modules.PurchaseInventory.Security
{
    /// <summary>Permission names; each is an authorization policy satisfied by a role claim of type <see cref="ClaimType"/>.</summary>
    public static class PurchaseInventoryPermissions
    {
        public const string ClaimType = "permission";

        public const string ProductView = "PI.Product.View";
        public const string ProductManage = "PI.Product.Manage";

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

        public static readonly IReadOnlyList<string> All = new[]
        {
            ProductView, ProductManage, RfqView, RfqManage, RfqAward,
            PrView, PrManage, PrApprove, PoView, PoManage, PoApprove, SelfApprove
        };
    }
}
