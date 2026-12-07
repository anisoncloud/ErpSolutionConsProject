using Erp.Core.Contracts.Inventory;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Services;

namespace Erp.Modules.Sales.DTOs
{
    /// <summary>A line as entered: the item, quantity and discount. Prices are never typed; <see cref="LineId"/> keeps a saved line's price.</summary>
    public class DocumentLineEditDto
    {
        public int LineId { get; set; }
        public int ProductId { get; set; }
        public decimal Quantity { get; set; }
        /// <summary>An amount, on the line's price basis (including VAT when the price does).</summary>
        public decimal Discount { get; set; }
    }

    /// <summary>The header fields both documents share, including custom VAT (either a rate or an amount, with a reason).</summary>
    public abstract class DocumentEditDto
    {
        public int Id { get; set; }
        public int CustomerId { get; set; }
        public string? Notes { get; set; }
        /// <summary>Re-price every line at today's prices instead of keeping the saved ones.</summary>
        public bool RefreshPrices { get; set; }
        public decimal? VatOverrideRate { get; set; }
        public decimal? VatOverrideAmount { get; set; }
        public string? VatOverrideReason { get; set; }
        public List<DocumentLineEditDto> Lines { get; set; } = new();
    }

    public class QuotationEditDto : DocumentEditDto
    {
        /// <summary>Null: today plus the validity in Sales settings.</summary>
        public DateTime? ValidUntil { get; set; }
    }

    public class SalesOrderEditDto : DocumentEditDto
    {
        public DateTime? ExpectedDate { get; set; }
        /// <summary>Null: the customer's terms.</summary>
        public int? PaymentTermsDays { get; set; }
        public string? DeliveryAddress { get; set; }
        public string? CustomerReference { get; set; }
    }

    public class DocumentLineDto
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string UnitCode { get; set; } = string.Empty;
        public CatalogItemKind Kind { get; set; }
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public bool PriceIncludesVat { get; set; }
        public decimal Discount { get; set; }
        public decimal VatRatePercent { get; set; }
        public decimal Net { get; set; }
        public decimal Vat { get; set; }
        public decimal Total { get; set; }
        public decimal DeliveredQuantity { get; set; }
        public decimal InvoicedQuantity { get; set; }
    }

    /// <summary>A quotation or an order for display.</summary>
    public class DocumentViewDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public int CustomerId { get; set; }
        public string CustomerCode { get; set; } = string.Empty;
        public string CustomerName { get; set; } = string.Empty;
        public bool CustomerIsProspect { get; set; }
        public DateTime DocumentDate { get; set; }
        public string? Notes { get; set; }
        public decimal Net { get; set; }
        public decimal CalculatedVat { get; set; }
        public decimal Vat { get; set; }
        public decimal Total { get; set; }
        public bool VatOverridden { get; set; }
        public decimal? VatOverrideRate { get; set; }
        public decimal? VatOverrideAmount { get; set; }
        public string? VatOverrideReason { get; set; }
        public string? VatOverrideBy { get; set; }
        public IReadOnlyList<VatRateSummary> VatByRate { get; set; } = Array.Empty<VatRateSummary>();
        public List<DocumentLineDto> Lines { get; set; } = new();
        public string? CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }

        // Quotation
        public DateTime? ValidUntil { get; set; }
        public bool IsExpired { get; set; }
        public int? SalesOrderId { get; set; }
        public string? RejectReason { get; set; }

        // Order
        public DateTime? ExpectedDate { get; set; }
        public int PaymentTermsDays { get; set; }
        public string? DeliveryAddress { get; set; }
        public string? CustomerReference { get; set; }
        public int? QuotationId { get; set; }
        public string? QuotationNumber { get; set; }
        public string? ApprovedBy { get; set; }
        public DateTime? ApprovedAt { get; set; }
        public string? RejectionReason { get; set; }
        public string? CancelReason { get; set; }
        public string? CloseReason { get; set; }

        // Invoice
        public int? InvoiceOrderId { get; set; }
        public string? OrderNumber { get; set; }
        public DateTime? DueDate { get; set; }
        public string? PostedBy { get; set; }
        public DateTime? PostedAt { get; set; }
        public decimal PaidAmount { get; set; }
        public decimal Unpaid { get; set; }
        public List<InvoicePaymentDto> Payments { get; set; } = new();
        /// <summary>Credit notes used against this invoice.</summary>
        public List<CreditUseDto> Credits { get; set; } = new();
        /// <summary>Returns and credit notes made against this invoice.</summary>
        public List<CreditRefDto> CreditDocuments { get; set; } = new();
        /// <summary>Some of it is not credited yet.</summary>
        public bool CanCredit { get; set; }
        public bool HasGoodsToReturn { get; set; }
    }

    public class DocumentListItemDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public DateTime DocumentDate { get; set; }
        public string CustomerName { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public decimal Total { get; set; }
        public DateTime? DueOrValidDate { get; set; }
    }

    /// <summary>The outcome of approving an order: a warning when it went over the credit limit and the setting allows that.</summary>
    public record ApprovalResult(string? Warning);

    public record CustomerOptionDto(int Id, string Code, string Name, bool IsProspect, int PaymentTermsDays)
    {
        public string Label => IsProspect ? $"{Name} (prospect)" : Name;
    }

    public static class StatusText
    {
        public static string Of(Quotation q, DateTime today) => q.IsExpired(today) ? "Expired" : q.Status.ToString();
        public static string Of(SalesInvoice i) => i.Status.ToString();
        public static string Of(SalesOrder o) => o.Status switch
        {
            SalesOrderStatus.PartiallyDelivered => "Partly delivered",
            _ => o.Status.ToString()
        };
    }
}
