using Erp.Modules.PurchaseInventory.Enums;

namespace Erp.Modules.PurchaseInventory.DTOs
{
    public class IssueListItemDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public DateTime IssueDate { get; set; }
        public string WarehouseName { get; set; } = string.Empty;
        public string IssuedTo { get; set; } = string.Empty;
        public StockIssueStatus Status { get; set; }
        public string? ProjectLabel { get; set; }
        public string? WorkArea { get; set; }
    }

    public class IssueEditDto
    {
        public int Id { get; set; }
        public string? Number { get; set; }
        public int WarehouseId { get; set; }
        public DateTime IssueDate { get; set; } = DateTime.Today;
        public string IssuedTo { get; set; } = string.Empty;
        public string? Purpose { get; set; }
        /// <summary>Construction project using the goods. With a project and no store, the project's site store.</summary>
        public int? ProjectId { get; set; }
        /// <summary>Where on the site, e.g. "3rd floor slab".</summary>
        public string? WorkArea { get; set; }
        public List<IssueLineEditDto> Lines { get; set; } = new();
    }

    public class IssueLineEditDto
    {
        public int ProductId { get; set; }
        public decimal Quantity { get; set; }
    }

    public class IssueDetailsDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public string WarehouseName { get; set; } = string.Empty;
        public DateTime IssueDate { get; set; }
        public string IssuedTo { get; set; } = string.Empty;
        public string? Purpose { get; set; }
        public int? ProjectId { get; set; }
        public string? ProjectLabel { get; set; }
        public string? WorkArea { get; set; }
        public StockIssueStatus Status { get; set; }
        public string? CreatedBy { get; set; }
        public string? PostedBy { get; set; }
        public DateTime? PostedAt { get; set; }
        public string? CancelReason { get; set; }
        public string? ReversalReason { get; set; }
        public List<StockDocumentLineDto> Lines { get; set; } = new();
    }

    public class AdjustmentListItemDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public DateTime AdjustmentDate { get; set; }
        public string WarehouseName { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
        public string? PreparedBy { get; set; }
        public StockAdjustmentStatus Status { get; set; }
    }

    public class AdjustmentEditDto
    {
        public int Id { get; set; }
        public string? Number { get; set; }
        public int WarehouseId { get; set; }
        public DateTime AdjustmentDate { get; set; } = DateTime.Today;
        public string Reason { get; set; } = string.Empty;
        public string? RejectionReason { get; set; }
        public List<AdjustmentLineEditDto> Lines { get; set; } = new();
    }

    public class AdjustmentLineEditDto
    {
        public int ProductId { get; set; }
        public decimal Quantity { get; set; }
        public decimal UnitCost { get; set; }
    }

    public class AdjustmentDetailsDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public string WarehouseName { get; set; } = string.Empty;
        public DateTime AdjustmentDate { get; set; }
        public string Reason { get; set; } = string.Empty;
        public StockAdjustmentStatus Status { get; set; }
        public string? CreatedBy { get; set; }
        public string? ApprovedBy { get; set; }
        public DateTime? ApprovedAt { get; set; }
        public string? RejectionReason { get; set; }
        public string? CancelReason { get; set; }
        public List<StockDocumentLineDto> Lines { get; set; } = new();
    }

    /// <summary>A line of an issue or adjustment. Cost and value are zero until posting (except the cost entered for added stock).</summary>
    public class StockDocumentLineDto
    {
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string? UnitCode { get; set; }
        public decimal Quantity { get; set; }
        public decimal UnitCost { get; set; }
        public decimal Value { get; set; }
        /// <summary>In the document's warehouse, now.</summary>
        public decimal OnHand { get; set; }
    }
}
