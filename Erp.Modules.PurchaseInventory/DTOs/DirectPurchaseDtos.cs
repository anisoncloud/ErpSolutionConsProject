using Erp.Core.Contracts.Accounting;
using Erp.Core.Contracts.Construction;
using Erp.Modules.PurchaseInventory.Enums;

namespace Erp.Modules.PurchaseInventory.DTOs
{
    public class DirectPurchaseListItemDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public DateTime PurchaseDate { get; set; }
        public string WarehouseName { get; set; } = string.Empty;
        public string? ProjectLabel { get; set; }
        /// <summary>The supplier's name, or the shop/seller written on a cash purchase.</summary>
        public string SellerName { get; set; } = string.Empty;
        public bool HasSupplier { get; set; }
        public string? BillNo { get; set; }
        public DirectPurchasePayment Payment { get; set; }
        public decimal Total { get; set; }
        public DirectPurchaseStatus Status { get; set; }
    }

    public class DirectPurchaseLineEditDto
    {
        public int ProductId { get; set; }
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal? TruckCount { get; set; }
        public string? VehicleNo { get; set; }
        public string? ChallanNo { get; set; }
    }

    public class DirectPurchaseEditDto
    {
        public int Id { get; set; }
        public string? Number { get; set; }
        public DateTime PurchaseDate { get; set; } = DateTime.Today;
        /// <summary>0: the project's site store when a project is chosen.</summary>
        public int WarehouseId { get; set; }
        public int? ProjectId { get; set; }
        public int? SupplierId { get; set; }
        public string? VendorName { get; set; }
        public string? BillNo { get; set; }
        public DirectPurchasePayment Payment { get; set; } = DirectPurchasePayment.Cash;
        public string? CashAccountCode { get; set; }
        public string? Notes { get; set; }
        public List<DirectPurchaseLineEditDto> Lines { get; set; } = new();
    }

    public class DirectPurchaseLineDto
    {
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string? UnitCode { get; set; }
        public bool IsStocked { get; set; }
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal Amount { get; set; }
        public decimal? TruckCount { get; set; }
        public string? VehicleNo { get; set; }
        public string? ChallanNo { get; set; }
    }

    public class DirectPurchaseDetailsDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public DateTime PurchaseDate { get; set; }
        public int WarehouseId { get; set; }
        public string WarehouseName { get; set; } = string.Empty;
        public int? ProjectId { get; set; }
        public string? ProjectLabel { get; set; }
        public int? SupplierId { get; set; }
        public string SellerName { get; set; } = string.Empty;
        public string? BillNo { get; set; }
        public DirectPurchasePayment Payment { get; set; }
        public string? CashAccountCode { get; set; }
        public string? CashAccountName { get; set; }
        public string? Notes { get; set; }
        public DirectPurchaseStatus Status { get; set; }
        public string? CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
        public string? PostedBy { get; set; }
        public DateTime? PostedAt { get; set; }
        public string? CancelReason { get; set; }
        public string? ReversalReason { get; set; }
        public List<DirectPurchaseLineDto> Lines { get; set; } = new();
        public decimal Total => Lines.Sum(l => l.Amount);
        /// <summary>The Accounting voucher of this purchase, when it has been sent.</summary>
        public string? VoucherNo { get; set; }
        public string? VoucherStatus { get; set; }
        public int? VoucherId { get; set; }
    }

    /// <summary>What the purchase form offers. Projects and cash accounts are empty when Construction or Accounting are absent.</summary>
    public class DirectPurchaseFormOptions
    {
        public List<WarehouseDto> Warehouses { get; set; } = new();
        public List<ProductDto> Products { get; set; } = new();
        public List<SupplierOptionDto> Suppliers { get; set; } = new();
        public IReadOnlyList<ProjectLookupDto> Projects { get; set; } = Array.Empty<ProjectLookupDto>();
        public IReadOnlyList<PostingAccountDto> CashAccounts { get; set; } = Array.Empty<PostingAccountDto>();
    }
}
