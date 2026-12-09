using Erp.Core.Contracts.Inventory;

namespace Erp.Modules.Sales.DTOs
{
    /// <summary>A line of a return or credit note form: an invoice line and the quantity to return or credit.</summary>
    public class CreditLineEditDto
    {
        public int SalesInvoiceLineId { get; set; }
        public decimal Quantity { get; set; }
        // Shown on the form only.
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string UnitCode { get; set; } = string.Empty;
        public CatalogItemKind Kind { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal Invoiced { get; set; }
        public decimal Credited { get; set; }
        public decimal Open { get; set; }
    }

    public class ReturnEditDto
    {
        public int Id { get; set; }
        public int SalesInvoiceId { get; set; }
        public int WarehouseId { get; set; }
        public DateTime ReturnDate { get; set; } = DateTime.Today;
        public string? Reason { get; set; }
        public List<CreditLineEditDto> Lines { get; set; } = new();
        // Shown on the form only.
        public string? InvoiceNumber { get; set; }
        public string? CustomerName { get; set; }
    }

    public class CreditNoteEditDto
    {
        public int Id { get; set; }
        public int SalesInvoiceId { get; set; }
        public DateTime NoteDate { get; set; } = DateTime.Today;
        public string? Reason { get; set; }
        public List<CreditLineEditDto> Lines { get; set; } = new();
        // Shown on the form only.
        public string? InvoiceNumber { get; set; }
        public string? CustomerName { get; set; }
    }

    public class CreditLineDto
    {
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
        /// <summary>Returns only: the cost the goods came back at.</summary>
        public decimal Cost { get; set; }
        public bool Stocked { get; set; }
    }

    public record CreditVatDto(decimal RatePercent, decimal Base, decimal Amount);

    /// <summary>A use of credit: on a credit note, the invoice it went to; on an invoice, the credit note it came from.</summary>
    public record CreditUseDto(int DocumentId, string DocumentNumber, decimal Amount, DateTime AppliedOn);

    /// <summary>A return or a credit note for display.</summary>
    public class CreditDocDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public int CustomerId { get; set; }
        public string CustomerName { get; set; } = string.Empty;
        public int SalesInvoiceId { get; set; }
        public string InvoiceNumber { get; set; } = string.Empty;
        public DateTime Date { get; set; }
        public string Reason { get; set; } = string.Empty;
        public string? CreatedBy { get; set; }
        public DateTime? SubmittedAt { get; set; }
        public string? ApprovedBy { get; set; }
        public DateTime? ApprovedAt { get; set; }
        public string? RejectionReason { get; set; }
        public string? CancelReason { get; set; }
        public List<CreditLineDto> Lines { get; set; } = new();

        // Return
        public string? WarehouseName { get; set; }
        public DateTime? StockDate { get; set; }
        public decimal TotalCost { get; set; }
        public int? CreditNoteId { get; set; }
        public string? CreditNoteNumber { get; set; }

        // Credit note
        public decimal Net { get; set; }
        public decimal Vat { get; set; }
        public decimal Total { get; set; }
        public decimal Unallocated { get; set; }
        public int? SalesReturnId { get; set; }
        public string? SalesReturnNumber { get; set; }
        public bool CustomerHasUnpaid { get; set; }
        public List<CreditVatDto> VatByCode { get; set; } = new();
        public List<CreditUseDto> Uses { get; set; } = new();
    }

    public class CreditListItemDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public DateTime Date { get; set; }
        public string CustomerName { get; set; } = string.Empty;
        public int SalesInvoiceId { get; set; }
        public string InvoiceNumber { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        /// <summary>Credit note: its total. Return: the cost of the goods that came back.</summary>
        public decimal Amount { get; set; }
        public decimal Unallocated { get; set; }
    }

    /// <summary>Using a credit note's remaining credit against invoices.</summary>
    public class CreditMatchFormDto
    {
        public int CreditNoteId { get; set; }
        public string? Number { get; set; }
        public string? CustomerName { get; set; }
        public decimal Unallocated { get; set; }
        public List<ReceiptMatchDto> Matches { get; set; } = new();
    }

    /// <summary>A return or credit note as listed on its invoice.</summary>
    public record CreditRefDto(int Id, string Number, string Kind, DateTime Date, string Status, decimal Amount);
}
