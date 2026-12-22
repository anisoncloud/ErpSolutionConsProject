using Erp.Core.Contracts.Accounting;
using Erp.Modules.PurchaseInventory.Enums;

namespace Erp.Modules.PurchaseInventory.DTOs
{
    /// <summary>A payment to enter against an order.</summary>
    public class OrderPaymentEditDto
    {
        public int OrderId { get; set; }
        public DateTime PaymentDate { get; set; } = DateTime.Today;
        public decimal Amount { get; set; }
        public string CashAccountCode { get; set; } = string.Empty;
        public string? Reference { get; set; }
        public string? Notes { get; set; }
    }

    /// <summary>The supplier's bill for the whole order, entered before the goods come.</summary>
    public class UpfrontBillEditDto
    {
        public int OrderId { get; set; }
        public string BillNo { get; set; } = string.Empty;
        public DateTime BillDate { get; set; } = DateTime.Today;
        public int? VatCodeId { get; set; }
    }

    public class OrderPaymentRowDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public DateTime PaymentDate { get; set; }
        public decimal Amount { get; set; }
        public string CashAccountCode { get; set; } = string.Empty;
        public string? Reference { get; set; }
        public string? Notes { get; set; }
        public SupplierPaymentStatus Status { get; set; }
        public string? CancelReason { get; set; }
        public string? CreatedBy { get; set; }
        public int? VoucherId { get; set; }
        public string? VoucherNo { get; set; }
        public string? VoucherStatus { get; set; }
        /// <summary>Once posted in Accounting: what is not matched to a bill yet (the supplier's advance).</summary>
        public decimal? Unmatched { get; set; }
    }

    /// <summary>A bill of the order: the upfront bill or a supplier invoice for a receipt.</summary>
    public class OrderBillRowDto
    {
        public bool IsUpfront { get; set; }
        /// <summary>The supplier invoice's id (per-receipt bills).</summary>
        public int? InvoiceId { get; set; }
        public string Number { get; set; } = string.Empty;
        public string SupplierBillNo { get; set; } = string.Empty;
        public DateTime Date { get; set; }
        /// <summary>Before tax, as billed.</summary>
        public decimal Amount { get; set; }
        public string Status { get; set; } = string.Empty;
        public int? VoucherId { get; set; }
        public string? VoucherNo { get; set; }
        public string? VoucherStatus { get; set; }
        /// <summary>Once posted in Accounting: what the supplier is still owed on it (with tax).</summary>
        public decimal? Outstanding { get; set; }
    }

    /// <summary>
    /// Money on one purchase order: what was ordered, received, billed and paid. Paid in full and delivered in installments: the advance
    /// left is paid − billed, and goods still to come are ordered − received.
    /// </summary>
    public class OrderMoneyDto
    {
        public int OrderId { get; set; }
        public string OrderNumber { get; set; } = string.Empty;
        public int SupplierId { get; set; }
        public PurchaseOrderStatus Status { get; set; }
        public decimal OrderTotal { get; set; }
        /// <summary>Received quantities at the order price.</summary>
        public decimal ReceivedValue { get; set; }
        public decimal StillToReceive => OrderTotal - ReceivedValue;
        public bool IsBilledUpfront { get; set; }
        public string? UpfrontVatCode { get; set; }
        public decimal Billed => Bills.Sum(b => b.Amount);
        public decimal Paid => Payments.Where(p => p.Status == SupplierPaymentStatus.Recorded).Sum(p => p.Amount);
        /// <summary>Paid but not billed yet (before tax): positive is an advance with the supplier.</summary>
        public decimal AdvanceLeft => Paid - Billed;
        public List<OrderPaymentRowDto> Payments { get; set; } = new();
        public List<OrderBillRowDto> Bills { get; set; } = new();
        public bool AccountingAvailable { get; set; }
        /// <summary>A posted payment has money left and a posted bill is still owed: they can be matched.</summary>
        public bool CanSettle { get; set; }
        /// <summary>Upfront billing is possible: approved or sent, nothing received, no invoice.</summary>
        public bool CanBillUpfront { get; set; }
        public bool CanPay => Status is PurchaseOrderStatus.Approved or PurchaseOrderStatus.Sent or PurchaseOrderStatus.PartiallyReceived or PurchaseOrderStatus.Received;
        public IReadOnlyList<PostingAccountDto> CashAccounts { get; set; } = Array.Empty<PostingAccountDto>();
        public IReadOnlyList<PurchaseTaxCodeDto> TaxCodes { get; set; } = Array.Empty<PurchaseTaxCodeDto>();
    }
}
