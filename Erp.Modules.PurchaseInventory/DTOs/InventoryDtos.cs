using Erp.Modules.PurchaseInventory.Enums;

namespace Erp.Modules.PurchaseInventory.DTOs
{
    public class WarehouseDto
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Address { get; set; }
        public bool IsActive { get; set; } = true;
        public bool AllowNegativeSales { get; set; } = true;
    }

    public class ReceiptListItemDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public int OrderId { get; set; }
        public string OrderNumber { get; set; } = string.Empty;
        public string SupplierName { get; set; } = string.Empty;
        public string WarehouseName { get; set; } = string.Empty;
        public DateTime ReceiptDate { get; set; }
        public GoodsReceiptStatus Status { get; set; }
    }

    public record ReceiptRefDto(int Id, string Number, DateTime ReceiptDate, GoodsReceiptStatus Status);

    public class ReceiptEditDto
    {
        public int Id { get; set; }
        public string? Number { get; set; }
        public int OrderId { get; set; }
        public string? OrderNumber { get; set; }
        public string? SupplierName { get; set; }
        public int WarehouseId { get; set; }
        public DateTime ReceiptDate { get; set; } = DateTime.Today;
        public string? DeliveryNote { get; set; }
        public string? Notes { get; set; }
        public List<ReceiptLineEditDto> Lines { get; set; } = new();
    }

    /// <summary>One order line on the receipt form. Only the order line id and the delivered quantity are used; the rest is for display.</summary>
    public class ReceiptLineEditDto
    {
        public int OrderLineId { get; set; }
        public decimal DeliveredQuantity { get; set; }
        public string? ProductLabel { get; set; }
        public string? UnitCode { get; set; }
        public decimal OrderedQuantity { get; set; }
        public decimal OpenQuantity { get; set; }
    }

    public class ReceiptDetailsDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public int OrderId { get; set; }
        public string OrderNumber { get; set; } = string.Empty;
        public string SupplierName { get; set; } = string.Empty;
        public string WarehouseName { get; set; } = string.Empty;
        public DateTime ReceiptDate { get; set; }
        public string? DeliveryNote { get; set; }
        public string? Notes { get; set; }
        public GoodsReceiptStatus Status { get; set; }
        public string? CreatedBy { get; set; }
        public string? InspectedBy { get; set; }
        public DateTime? InspectedAt { get; set; }
        public string? PostedBy { get; set; }
        public DateTime? PostedAt { get; set; }
        public string? CancelReason { get; set; }
        public string? ReversalReason { get; set; }
        public List<ReceiptLineViewDto> Lines { get; set; } = new();
    }

    public class ReceiptLineViewDto
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string? UnitCode { get; set; }
        public decimal DeliveredQuantity { get; set; }
        public decimal AcceptedQuantity { get; set; }
        public decimal RejectedQuantity { get; set; }
        public string? RejectionReason { get; set; }
        public decimal UnitCost { get; set; }
        /// <summary>Still expected on the order line.</summary>
        public decimal OpenQuantity { get; set; }
    }

    public class InspectionDto
    {
        public int Id { get; set; }
        public List<InspectionLineDto> Lines { get; set; } = new();
    }

    public class InspectionLineDto
    {
        public int LineId { get; set; }
        public decimal AcceptedQuantity { get; set; }
        public string? RejectionReason { get; set; }
    }

    public class StockBalanceDto
    {
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string? UnitCode { get; set; }
        public int WarehouseId { get; set; }
        public string WarehouseName { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        public decimal AverageCost { get; set; }
        public decimal Value { get; set; }
    }

    public class StockCardDto
    {
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string? UnitCode { get; set; }
        public int? WarehouseId { get; set; }
        public List<StockBalanceDto> Balances { get; set; } = new();
        /// <summary>Newest first, capped.</summary>
        public List<StockMovementDto> Movements { get; set; } = new();
        public bool Truncated { get; set; }
    }

    public class StockMovementDto
    {
        public DateTime Date { get; set; }
        public string WarehouseName { get; set; } = string.Empty;
        public StockMovementType Type { get; set; }
        public int ReferenceId { get; set; }
        public string ReferenceNumber { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        public decimal UnitCost { get; set; }
        public decimal Value { get; set; }
        public decimal BalanceQuantity { get; set; }
        public decimal BalanceValue { get; set; }
    }
}
