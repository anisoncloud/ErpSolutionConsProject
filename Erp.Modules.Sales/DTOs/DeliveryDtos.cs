using Erp.Core.Contracts.Inventory;

namespace Erp.Modules.Sales.DTOs
{
    public class DeliveryLineEditDto
    {
        public int SalesOrderLineId { get; set; }
        public decimal Quantity { get; set; }
        // Shown on the form only.
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string UnitCode { get; set; } = string.Empty;
        public bool Stocked { get; set; }
        public decimal Ordered { get; set; }
        public decimal ToDeliver { get; set; }
        public decimal? InStock { get; set; }
    }

    public class DeliveryEditDto
    {
        public int Id { get; set; }
        public int SalesOrderId { get; set; }
        public string? OrderNumber { get; set; }
        public string? CustomerName { get; set; }
        public int WarehouseId { get; set; }
        public DateTime DeliveryDate { get; set; } = DateTime.Today;
        public string? Notes { get; set; }
        public List<DeliveryLineEditDto> Lines { get; set; } = new();
    }

    public class DeliveryLineDto
    {
        public int Id { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string UnitCode { get; set; } = string.Empty;
        public CatalogItemKind Kind { get; set; }
        public decimal Quantity { get; set; }
        public bool Stocked { get; set; }
        public decimal Cost { get; set; }
    }

    public class DeliveryDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public int SalesOrderId { get; set; }
        public string OrderNumber { get; set; } = string.Empty;
        public int CustomerId { get; set; }
        public string CustomerName { get; set; } = string.Empty;
        public string? DeliveryAddress { get; set; }
        public int WarehouseId { get; set; }
        public string WarehouseName { get; set; } = string.Empty;
        public DateTime DeliveryDate { get; set; }
        public DateTime? StockDate { get; set; }
        public string? Notes { get; set; }
        public string? CreatedBy { get; set; }
        public string? PostedBy { get; set; }
        public string? CancelReason { get; set; }
        public string? ReverseReason { get; set; }
        public string? ReversedBy { get; set; }
        public DateTime? ReverseStockDate { get; set; }
        public decimal TotalCost { get; set; }
        /// <summary>A posted delivery none of whose quantity the order has invoiced yet.</summary>
        public bool CanReverse { get; set; }
        public List<DeliveryLineDto> Lines { get; set; } = new();
    }

    public class DeliveryListItemDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public DateTime DeliveryDate { get; set; }
        public string OrderNumber { get; set; } = string.Empty;
        public int SalesOrderId { get; set; }
        public string CustomerName { get; set; } = string.Empty;
        public string WarehouseName { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
    }

    /// <summary>A delivery as listed on its order.</summary>
    public record DeliveryRefDto(int Id, string Number, DateTime DeliveryDate, string Status);
}

namespace Erp.Modules.Sales.DTOs
{
    /// <summary>One sales event for Accounting, with its voucher's state when it was sent.</summary>
    public class SalesPostingDto
    {
        public string Key { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string DocumentNumber { get; set; } = string.Empty;
        /// <summary>The Sales controller showing the document; empty when it belongs to another module.</summary>
        public string Controller { get; set; } = string.Empty;
        public int? DocumentId { get; set; }
        public DateTime Date { get; set; }
        public decimal Amount { get; set; }
        public int? VoucherId { get; set; }
        public string? VoucherStatus { get; set; }
        public string? VoucherNo { get; set; }
        /// <summary>A receipt's match to an invoice that Accounting has applied (a match has no voucher of its own).</summary>
        public bool Matched { get; set; }
        /// <summary>Why it cannot be sent yet (a match waits until Accounting has posted its receipt and invoice).</summary>
        public string? WaitingFor { get; set; }
        public bool Sent => VoucherId is not null || Matched;
    }
}
