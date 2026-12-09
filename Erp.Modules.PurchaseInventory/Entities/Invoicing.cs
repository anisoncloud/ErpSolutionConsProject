using Erp.Core;
using Erp.Modules.PurchaseInventory.Enums;

namespace Erp.Modules.PurchaseInventory.Entities
{
    /// <summary>The accounts (by code) that stock and supplier invoices post to. A single row.</summary>
    public class PostingSettings : BaseEntity
    {
        public string InventoryAccount { get; set; } = string.Empty;
        /// <summary>Goods received not invoiced: credited by a receipt, cleared by the supplier invoice.</summary>
        public string GrniAccount { get; set; } = string.Empty;
        /// <summary>Received things that are not stocked (services).</summary>
        public string NonStockAccount { get; set; } = string.Empty;
        public string ConsumptionAccount { get; set; } = string.Empty;
        public string AdjustmentAccount { get; set; } = string.Empty;
        public string PriceVarianceAccount { get; set; } = string.Empty;
        /// <summary>How far an invoice price may differ from the order price, in percent, and still match.</summary>
        public decimal PriceTolerancePercent { get; set; }

        public void Validate()
        {
            var all = new[] { InventoryAccount, GrniAccount, NonStockAccount, ConsumptionAccount, AdjustmentAccount, PriceVarianceAccount };
            if (all.Any(string.IsNullOrWhiteSpace)) throw new PiDomainException("Choose every account.");
            var others = all.Where((_, i) => i != 1);
            if (others.Contains(GrniAccount, StringComparer.OrdinalIgnoreCase))
                throw new PiDomainException("The goods-received-not-invoiced account must be an account of its own.");
            if (new[] { NonStockAccount, ConsumptionAccount, AdjustmentAccount, PriceVarianceAccount }.Contains(InventoryAccount, StringComparer.OrdinalIgnoreCase))
                throw new PiDomainException("The inventory account cannot also be used for expenses or differences.");
            if (PriceTolerancePercent is < 0 or > 100) throw new PiDomainException("The price tolerance must be between 0 and 100 percent.");
        }
    }

    /// <summary>One invoice line, against one goods receipt line. The order price is what the goods were received at.</summary>
    public record InvoiceLineInput(int ReceiptLineId, int ProductId, decimal Quantity, decimal UnitPrice, decimal OrderPrice);

    /// <summary>
    /// A supplier's bill matched to goods receipts. Draft, approved (then sent to Accounting as a draft purchase voucher),
    /// or cancelled. A price difference beyond the tolerance needs a reason and someone other than the preparer.
    /// </summary>
    public class SupplierInvoice : BaseEntity
    {
        private readonly List<SupplierInvoiceLine> _lines = new();

        private SupplierInvoice() { }

        public string Number { get; private set; } = string.Empty;
        public int SupplierId { get; private set; }
        public int OrderId { get; private set; }
        public string SupplierInvoiceNo { get; private set; } = string.Empty;
        public DateTime InvoiceDate { get; private set; }
        public DateTime? DueDate { get; private set; }
        public int? VatCodeId { get; private set; }
        public int? WithholdingCodeId { get; private set; }
        public string? Notes { get; private set; }
        public SupplierInvoiceStatus Status { get; private set; } = SupplierInvoiceStatus.Draft;
        public string? ApprovedBy { get; private set; }
        public DateTime? ApprovedAt { get; private set; }
        public string? MismatchReason { get; private set; }
        public string? CancelReason { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();
        public IReadOnlyCollection<SupplierInvoiceLine> Lines => _lines;

        /// <summary>Before tax, as billed.</summary>
        public decimal Total => _lines.Sum(l => l.Total);
        /// <summary>The same quantities at the price they were received at.</summary>
        public decimal ReceivedTotal => _lines.Sum(l => l.ReceivedValue);

        public static SupplierInvoice Create(string number, int supplierId, int orderId, string? by)
        {
            if (string.IsNullOrWhiteSpace(number)) throw new PiDomainException("The invoice number is required.");
            if (supplierId <= 0 || orderId <= 0) throw new PiDomainException("An invoice needs a purchase order.");
            return new SupplierInvoice { Number = number, SupplierId = supplierId, OrderId = orderId, CreatedBy = by };
        }

        private void RequireDraft()
        {
            if (Status != SupplierInvoiceStatus.Draft) throw new PiDomainException("Only a draft invoice can be changed.");
        }

        public void SetHeader(string supplierInvoiceNo, DateTime invoiceDate, DateTime? dueDate, int? vatCodeId, int? withholdingCodeId,
            string? notes, DateTime today, string? by)
        {
            RequireDraft();
            var no = (supplierInvoiceNo ?? "").Trim();
            if (no.Length is 0 or > 50) throw new PiDomainException("Enter the supplier's invoice number (up to 50 characters).");
            if (invoiceDate.Date > today.Date) throw new PiDomainException("The invoice date cannot be in the future.");
            if (dueDate is DateTime due && due.Date < invoiceDate.Date) throw new PiDomainException("The due date cannot be before the invoice date.");
            if (notes?.Length > 300) throw new PiDomainException("The notes can be up to 300 characters.");
            SupplierInvoiceNo = no;
            InvoiceDate = invoiceDate.Date;
            DueDate = dueDate?.Date;
            VatCodeId = vatCodeId is > 0 ? vatCodeId : null;
            WithholdingCodeId = withholdingCodeId is > 0 ? withholdingCodeId : null;
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
            Touch(by);
        }

        public void SetLines(IEnumerable<InvoiceLineInput> lines, string? by)
        {
            RequireDraft();
            var list = lines.ToList();
            if (list.Count == 0) throw new PiDomainException("Enter the quantity billed on at least one line.");
            if (list.Select(l => l.ReceiptLineId).Distinct().Count() != list.Count) throw new PiDomainException("A receipt line can appear only once on an invoice.");
            if (list.Any(l => l.Quantity <= 0)) throw new PiDomainException("Every quantity must be greater than zero.");
            if (list.Any(l => l.UnitPrice <= 0)) throw new PiDomainException("Every price must be greater than zero.");
            foreach (var gone in _lines.Where(e => list.All(l => l.ReceiptLineId != e.ReceiptLineId)).ToList()) _lines.Remove(gone);
            foreach (var l in list)
            {
                var existing = _lines.FirstOrDefault(e => e.ReceiptLineId == l.ReceiptLineId);
                if (existing is null)
                    _lines.Add(new SupplierInvoiceLine { ReceiptLineId = l.ReceiptLineId, ProductId = l.ProductId, Quantity = l.Quantity, UnitPrice = l.UnitPrice, OrderPrice = l.OrderPrice, CreatedBy = by });
                else { existing.Quantity = l.Quantity; existing.UnitPrice = l.UnitPrice; existing.OrderPrice = l.OrderPrice; }
            }
            Touch(by);
        }

        public bool HasPriceMismatch(decimal tolerancePercent) => _lines.Any(l => !l.PriceMatches(tolerancePercent));

        public void Approve(string? by, decimal tolerancePercent, bool canApproveMismatch, bool canSelfApprove, string? mismatchReason, DateTime now)
        {
            RequireDraft();
            if (_lines.Count == 0) throw new PiDomainException("The invoice has no lines.");
            if (HasPriceMismatch(tolerancePercent))
            {
                if (!canApproveMismatch) throw new PiDomainException("The price differs from the order, and you may not accept price differences.");
                Rules.CheckApprover(CreatedBy, by, canSelfApprove);
                MismatchReason = Rules.Reason(mismatchReason, "accept a price difference");
            }
            else MismatchReason = null;
            Status = SupplierInvoiceStatus.Approved;
            ApprovedBy = by;
            ApprovedAt = now;
            Touch(by);
        }

        /// <summary>The caller must first make sure Accounting holds no live voucher for it.</summary>
        public void Cancel(string reason, string? by)
        {
            if (Status == SupplierInvoiceStatus.Cancelled) throw new PiDomainException("The invoice is already cancelled.");
            CancelReason = Rules.Reason(reason, "cancel");
            Status = SupplierInvoiceStatus.Cancelled;
            Touch(by);
        }

        private void Touch(string? by) { UpdatedBy = by; UpdatedAt = DateTime.UtcNow; }
    }

    public class SupplierInvoiceLine : BaseEntity
    {
        public int InvoiceId { get; set; }
        public int ReceiptLineId { get; set; }
        public int ProductId { get; set; }
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal OrderPrice { get; set; }

        public decimal Total => Money(Quantity * UnitPrice);
        public decimal ReceivedValue => Money(Quantity * OrderPrice);

        public bool PriceMatches(decimal tolerancePercent) => Math.Abs(UnitPrice - OrderPrice) <= OrderPrice * tolerancePercent / 100m;

        private static decimal Money(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
    }
}
