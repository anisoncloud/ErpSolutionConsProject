using Erp.Modules.Sales.Entities;

namespace Erp.Modules.Sales.DTOs
{
    /// <summary>An unpaid invoice offered for matching, with the amount to match.</summary>
    public class ReceiptMatchDto
    {
        public int InvoiceId { get; set; }
        public decimal Amount { get; set; }
        // Shown on the form only.
        public string InvoiceNumber { get; set; } = string.Empty;
        public DateTime InvoiceDate { get; set; }
        public DateTime DueDate { get; set; }
        public decimal Total { get; set; }
        public decimal Unpaid { get; set; }
    }

    public class ReceiptEditDto
    {
        public int Id { get; set; }
        public int CustomerId { get; set; }
        public DateTime ReceiptDate { get; set; } = DateTime.Today;
        public ReceiptMethod Method { get; set; } = ReceiptMethod.Cash;
        public string? Reference { get; set; }
        public string? CashAccountCode { get; set; }
        public decimal Amount { get; set; }
        public string? Notes { get; set; }
        public List<ReceiptMatchDto> Matches { get; set; } = new();
        // Shown on the form only.
        public string? CustomerName { get; set; }
    }

    /// <summary>Matching a posted receipt's advance to invoices.</summary>
    public class ReceiptMatchFormDto
    {
        public int ReceiptId { get; set; }
        public string? ReceiptNumber { get; set; }
        public string? CustomerName { get; set; }
        public decimal Unallocated { get; set; }
        public List<ReceiptMatchDto> Matches { get; set; } = new();
    }

    public record ReceiptAllocationDto(int InvoiceId, string InvoiceNumber, decimal Amount, bool IsApplied, DateTime? AppliedOn);

    public class ReceiptDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public int CustomerId { get; set; }
        public string CustomerName { get; set; } = string.Empty;
        public bool CustomerIsProspect { get; set; }
        public DateTime ReceiptDate { get; set; }
        public string Method { get; set; } = string.Empty;
        public string? Reference { get; set; }
        public string CashAccount { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public decimal Matched { get; set; }
        public decimal Unallocated { get; set; }
        public string? Notes { get; set; }
        public string? CreatedBy { get; set; }
        public string? PostedBy { get; set; }
        public DateTime? PostedAt { get; set; }
        public string? CancelReason { get; set; }
        /// <summary>The customer has posted invoices still unpaid (a posted receipt's advance can be matched to them).</summary>
        public bool CustomerHasUnpaid { get; set; }
        public List<ReceiptAllocationDto> Allocations { get; set; } = new();
    }

    public class ReceiptListItemDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public DateTime ReceiptDate { get; set; }
        public string CustomerName { get; set; } = string.Empty;
        public string Method { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public decimal Unallocated { get; set; }
        public string Status { get; set; } = string.Empty;
    }

    /// <summary>A receipt's match to an invoice, as shown on the invoice.</summary>
    public record InvoicePaymentDto(int ReceiptId, string ReceiptNumber, decimal Amount, DateTime? AppliedOn);

    public static class ReceiptText
    {
        public static string Of(ReceiptMethod m) => m switch
        {
            ReceiptMethod.BankTransfer => "Bank transfer",
            ReceiptMethod.MobileWallet => "Mobile wallet",
            _ => m.ToString()
        };
    }
}
