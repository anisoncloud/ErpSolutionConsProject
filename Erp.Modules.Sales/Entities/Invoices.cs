using Erp.Core;
using Erp.Modules.Sales.Services;

namespace Erp.Modules.Sales.Entities
{
    public enum SalesInvoiceStatus { Draft = 1, Posted = 2, Cancelled = 3 }

    public class SalesInvoiceLine : SalesLine
    {
        public int SalesInvoiceId { get; set; }
        public int SalesOrderLineId { get; set; }
        /// <summary>What approved credit notes (with or without goods coming back) have credited of this line.</summary>
        public decimal CreditedQuantity { get; set; }
    }

    /// <summary>
    /// The VAT an invoice charged under one VAT code: the net of its lines with that code (base), the VAT and the rate used. This is what
    /// goes to Accounting, so the books carry exactly the VAT on the invoice. The amounts add up to the invoice's net and VAT.
    /// </summary>
    public class SalesInvoiceVat : BaseEntity
    {
        public int SalesInvoiceId { get; set; }
        public int VatCodeId { get; set; }
        public decimal RatePercent { get; set; }
        public decimal Base { get; set; }
        public decimal Amount { get; set; }
    }

    /// <summary>
    /// A customer invoice (<c>INV-</c>) for one order: goods up to what was delivered, services up to what was ordered, never more
    /// than is not invoiced yet. Prices, VAT rates, discounts and custom VAT come from the order as approved (see
    /// <see cref="InvoiceCalculator"/>). Draft → Posted (counts on the order, makes the buyer an Accounting customer, and is sent to
    /// Accounting) or Cancelled. A posted invoice is corrected by a credit note (slice 6), not changed.
    /// </summary>
    public class SalesInvoice : SalesDocument
    {
        private readonly List<SalesInvoiceLine> _lines = new();
        private readonly List<SalesInvoiceVat> _vat = new();

        private SalesInvoice() { }

        public int SalesOrderId { get; private set; }
        public DateTime DueDate { get; private set; }
        public SalesInvoiceStatus Status { get; private set; } = SalesInvoiceStatus.Draft;
        public string? PostedBy { get; private set; }
        public DateTime? PostedAt { get; private set; }
        /// <summary>The Accounting customer the invoice is sent to, fixed when posted.</summary>
        public int? AccountingPartyId { get; private set; }
        public string? CancelReason { get; private set; }
        /// <summary>What customer receipts have paid of it (their matches).</summary>
        public decimal PaidAmount { get; private set; }
        public IReadOnlyCollection<SalesInvoiceLine> Lines => _lines;
        public IReadOnlyCollection<SalesInvoiceVat> VatLines => _vat;
        protected override IEnumerable<SalesLine> AllLines => _lines;

        public static SalesInvoice Create(string number, SalesOrder order, DateTime date, string? notes, DateTime today, string? by)
        {
            if (string.IsNullOrWhiteSpace(number)) throw new SalesDomainException("The invoice number is required.");
            var i = new SalesInvoice { Number = number, SalesOrderId = order.Id, CustomerId = order.CustomerId, CreatedBy = by };
            i.SetHeader(order, date, notes, today, by, creating: true);
            return i;
        }

        private void RequireDraft()
        {
            if (Status != SalesInvoiceStatus.Draft) throw new SalesDomainException("Only a draft invoice can be changed.");
        }

        public void SetHeader(SalesOrder order, DateTime date, string? notes, DateTime today, string? by, bool creating = false)
        {
            if (!creating) RequireDraft();
            if (date.Date > today.Date) throw new SalesDomainException("An invoice cannot be dated in the future.");
            if (date.Date < order.DocumentDate) throw new SalesDomainException("An invoice cannot be dated before its order.");
            DocumentDate = date.Date;
            DueDate = date.Date.AddDays(order.PaymentTermsDays);
            Notes = DocumentRules.Text(notes, 1000, "The notes");
            Touch(by);
        }

        /// <summary>The lines and VAT worked out by <see cref="InvoiceCalculator"/>; custom VAT keeps who set it on the order, and when.</summary>
        public void SetLines(InvoiceCalculation calc, SalesOrder order, string? by)
        {
            RequireDraft();
            if (calc.Lines.Count == 0) throw new SalesDomainException("Enter a quantity on at least one line.");
            _lines.Clear();
            foreach (var (orderLineId, p) in calc.Lines)
            {
                var line = new SalesInvoiceLine { SalesOrderLineId = orderLineId };
                line.Apply(p, by);
                _lines.Add(line);
            }
            _vat.Clear();
            foreach (var v in calc.VatByCode)
                _vat.Add(new SalesInvoiceVat { VatCodeId = v.VatCodeId, RatePercent = v.RatePercent, Base = v.Base, Amount = v.Amount, CreatedBy = by });
            ApplyTotals(calc.Totals, calc.Custom, order.VatOverrideReason, order.VatOverrideBy, order.VatOverrideAt ?? DateTime.UtcNow);
            Touch(by);
        }

        public void Post(int? accountingPartyId, DateTime now, string? by)
        {
            RequireDraft();
            if (_lines.Count == 0) throw new SalesDomainException("Enter a quantity on at least one line.");
            Status = SalesInvoiceStatus.Posted;
            AccountingPartyId = accountingPartyId;
            PostedBy = by;
            PostedAt = now;
            Touch(by);
        }

        public void Cancel(string reason, string? by)
        {
            RequireDraft();
            CancelReason = DocumentRules.Reason(reason, "cancel");
            Status = SalesInvoiceStatus.Cancelled;
            Touch(by);
        }

        /// <summary>What the customer still owes on it.</summary>
        public decimal Unpaid => Status == SalesInvoiceStatus.Posted ? Total - PaidAmount : 0;

        /// <summary>A receipt's match pays part of a posted invoice of the same customer.</summary>
        public void ApplyPayment(int customerId, decimal amount, string? by)
        {
            if (Status != SalesInvoiceStatus.Posted) throw new SalesDomainException($"{Number} is not posted, so it cannot be paid.");
            if (customerId != CustomerId) throw new SalesDomainException($"{Number} belongs to another customer.");
            if (amount <= 0) throw new SalesDomainException("A matched amount must be greater than zero.");
            if (amount > Unpaid) throw new SalesDomainException($"{Number}: only {Unpaid:N2} is unpaid.");
            PaidAmount += amount;
            Touch(by);
        }
    }
}
