using Erp.Modules.PurchaseInventory.Enums;

namespace Erp.Modules.PurchaseInventory.DTOs
{
    public class RfqListItemDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public RfqStatus Status { get; set; }
        public DateTime ResponseDueDate { get; set; }
        public int LineCount { get; set; }
        public int SupplierCount { get; set; }
        public int QuotationCount { get; set; }
    }

    /// <summary>Header, lines and invited suppliers of an RFQ, for editing (draft) and for display.</summary>
    public class RfqEditDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? Description { get; set; }
        public DateTime ResponseDueDate { get; set; } = DateTime.Today.AddDays(7);
        public List<RfqLineEditDto> Lines { get; set; } = new();
        public List<int> SupplierIds { get; set; } = new();
    }

    public class RfqLineEditDto
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public decimal Quantity { get; set; }
        public string? Specification { get; set; }
    }

    public class RfqDetailsDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? Description { get; set; }
        public RfqStatus Status { get; set; }
        public DateTime? IssueDate { get; set; }
        public DateTime ResponseDueDate { get; set; }
        public string? CancelReason { get; set; }
        public int? AwardedQuotationId { get; set; }
        public string? AwardReason { get; set; }
        public string? AwardedBy { get; set; }
        public DateTime? AwardedAt { get; set; }
        public List<RfqLineViewDto> Lines { get; set; } = new();
        public List<RfqSupplierViewDto> Suppliers { get; set; } = new();
    }

    public class RfqLineViewDto
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string? UnitCode { get; set; }
        public decimal Quantity { get; set; }
        public string? Specification { get; set; }
    }

    public class RfqSupplierViewDto
    {
        public int SupplierId { get; set; }
        public string Name { get; set; } = string.Empty;
        public int? QuotationId { get; set; }
        public decimal? QuotationTotal { get; set; }
        public QuotationStatus? QuotationStatus { get; set; }
    }

    public class QuotationEditDto
    {
        public int Id { get; set; }
        public int RfqId { get; set; }
        public int SupplierId { get; set; }
        public string? SupplierName { get; set; }
        public string? Reference { get; set; }
        public DateTime QuotationDate { get; set; } = DateTime.Today;
        public DateTime? ValidUntil { get; set; }
        public int PaymentTermsDays { get; set; }
        public int LeadTimeDays { get; set; }
        public string? Notes { get; set; }
        public QuotationStatus Status { get; set; } = QuotationStatus.Received;
        /// <summary>One row per RFQ line. A blank price means "not quoted".</summary>
        public List<QuotationLineEditDto> Lines { get; set; } = new();
        public List<NegotiationNoteDto> NegotiationNotes { get; set; } = new();
    }

    public class QuotationLineEditDto
    {
        public int RfqLineId { get; set; }
        public string ProductLabel { get; set; } = string.Empty;
        public decimal RfqQuantity { get; set; }
        public decimal? UnitPrice { get; set; }
        public decimal? Quantity { get; set; }
        public string? Remarks { get; set; }
    }

    public class NegotiationNoteDto
    {
        public DateTime At { get; set; }
        public string? By { get; set; }
        public string Text { get; set; } = string.Empty;
        public bool IsSystem { get; set; }
    }

    // ---- comparison ----

    public class ComparisonDto
    {
        public int RfqId { get; set; }
        public List<ComparisonQuoteDto> Quotations { get; set; } = new();
        public List<ComparisonLineDto> Lines { get; set; } = new();
    }

    public class ComparisonQuoteDto
    {
        public int QuotationId { get; set; }
        public int SupplierId { get; set; }
        public string SupplierName { get; set; } = string.Empty;
        public string? Reference { get; set; }
        public decimal Total { get; set; }
        public bool CoversAllLines { get; set; }
        public int PaymentTermsDays { get; set; }
        public int LeadTimeDays { get; set; }
        public DateTime? ValidUntil { get; set; }
        public bool IsExpired { get; set; }
        /// <summary>Lowest total among quotations that cover every line and have not expired.</summary>
        public bool IsLowestTotal { get; set; }
        public QuotationStatus Status { get; set; }
    }

    public class ComparisonLineDto
    {
        public int RfqLineId { get; set; }
        public string Product { get; set; } = string.Empty;
        public string? UnitCode { get; set; }
        public decimal Quantity { get; set; }
        /// <summary>Keyed by quotation id. Missing key = the supplier did not quote this line.</summary>
        public Dictionary<int, ComparisonCellDto> Cells { get; set; } = new();
    }

    public class ComparisonCellDto
    {
        public decimal UnitPrice { get; set; }
        public decimal Quantity { get; set; }
        public decimal Total { get; set; }
        public bool IsLowestPrice { get; set; }
    }
}
