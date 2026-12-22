using Erp.Modules.PurchaseInventory.Enums;

namespace Erp.Modules.PurchaseInventory.DTOs
{
    public class PostingSettingsDto
    {
        public string InventoryAccount { get; set; } = string.Empty;
        public string GrniAccount { get; set; } = string.Empty;
        public string NonStockAccount { get; set; } = string.Empty;
        public string ConsumptionAccount { get; set; } = string.Empty;
        public string AdjustmentAccount { get; set; } = string.Empty;
        public string PriceVarianceAccount { get; set; } = string.Empty;
        public decimal PriceTolerancePercent { get; set; }
        /// <summary>Optional: needed only for orders billed in full before delivery.</summary>
        public string? PrepaidGoodsAccount { get; set; }
    }

    public class InvoiceListItemDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public string SupplierInvoiceNo { get; set; } = string.Empty;
        public string SupplierName { get; set; } = string.Empty;
        public int OrderId { get; set; }
        public string OrderNumber { get; set; } = string.Empty;
        public DateTime InvoiceDate { get; set; }
        public decimal Total { get; set; }
        public SupplierInvoiceStatus Status { get; set; }
        /// <summary>Status of the voucher in Accounting; null when there is none.</summary>
        public string? VoucherStatus { get; set; }
    }

    public class InvoiceEditDto
    {
        public int Id { get; set; }
        public string? Number { get; set; }
        public int OrderId { get; set; }
        public string? OrderNumber { get; set; }
        public string? SupplierName { get; set; }
        public string SupplierInvoiceNo { get; set; } = string.Empty;
        public DateTime InvoiceDate { get; set; } = DateTime.Today;
        public DateTime? DueDate { get; set; }
        public int? VatCodeId { get; set; }
        public int? WithholdingCodeId { get; set; }
        public string? Notes { get; set; }
        public List<InvoiceLineEditDto> Lines { get; set; } = new();
    }

    /// <summary>One receipt line on the invoice form. Only the id, quantity and price are used; the rest is for display.</summary>
    public class InvoiceLineEditDto
    {
        public int ReceiptLineId { get; set; }
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public string? ReceiptNumber { get; set; }
        public string? ProductLabel { get; set; }
        public decimal AcceptedQuantity { get; set; }
        public decimal UninvoicedQuantity { get; set; }
        public decimal OrderPrice { get; set; }
    }

    public class InvoiceDetailsDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public string SupplierInvoiceNo { get; set; } = string.Empty;
        public string SupplierName { get; set; } = string.Empty;
        public int OrderId { get; set; }
        public string OrderNumber { get; set; } = string.Empty;
        public DateTime InvoiceDate { get; set; }
        public DateTime? DueDate { get; set; }
        public string? VatCode { get; set; }
        public string? WithholdingCode { get; set; }
        public string? Notes { get; set; }
        public SupplierInvoiceStatus Status { get; set; }
        public string? CreatedBy { get; set; }
        public string? ApprovedBy { get; set; }
        public DateTime? ApprovedAt { get; set; }
        public string? MismatchReason { get; set; }
        public string? CancelReason { get; set; }
        public decimal Total { get; set; }
        public decimal ReceivedTotal { get; set; }
        public decimal PriceTolerancePercent { get; set; }
        public bool HasPriceMismatch { get; set; }
        public bool AccountingAvailable { get; set; }
        public int? VoucherId { get; set; }
        public string? VoucherStatus { get; set; }
        public string? VoucherNo { get; set; }
        /// <summary>The journal that goes with a bill below the received value, when one is needed.</summary>
        public bool NeedsDifferenceJournal { get; set; }
        public int? DifferenceVoucherId { get; set; }
        public string? DifferenceVoucherStatus { get; set; }
        public List<InvoiceMatchLineDto> Lines { get; set; } = new();
    }

    /// <summary>The three-way match of one line: ordered, received, billed.</summary>
    public class InvoiceMatchLineDto
    {
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public int ReceiptId { get; set; }
        public string ReceiptNumber { get; set; } = string.Empty;
        public decimal OrderedQuantity { get; set; }
        public decimal OrderPrice { get; set; }
        public decimal AcceptedQuantity { get; set; }
        /// <summary>Billed on other invoices that are not cancelled.</summary>
        public decimal InvoicedElsewhere { get; set; }
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal Total { get; set; }
        public bool PriceMatches { get; set; }
    }

    /// <summary>A stock event and whether Accounting has its entry.</summary>
    public class StockPostingDto
    {
        /// <summary>The source key, e.g. GRN:12 or ISS-REV:4.</summary>
        public string Key { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string DocumentNumber { get; set; } = string.Empty;
        public string Controller { get; set; } = string.Empty;
        public int DocumentId { get; set; }
        public DateTime Date { get; set; }
        public decimal Amount { get; set; }
        public int? VoucherId { get; set; }
        public string? VoucherStatus { get; set; }
        public string? VoucherNo { get; set; }
    }
}
