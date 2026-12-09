using Erp.Core;
using Erp.Core.Contracts.Inventory;

namespace Erp.Modules.Sales.Entities
{
    /// <summary>Returns and credit notes: prepared, submitted, approved by someone else (maker-checker), or cancelled while not approved.</summary>
    public enum CreditStatus { Draft = 1, Submitted = 2, Approved = 3, Cancelled = 4 }

    /// <summary>The maker-checker steps both documents share.</summary>
    public abstract class CreditDocument : BaseEntity
    {
        public string Number { get; protected set; } = string.Empty;
        public int SalesInvoiceId { get; protected set; }
        public int CustomerId { get; protected set; }
        public string Reason { get; protected set; } = string.Empty;
        public CreditStatus Status { get; protected set; } = CreditStatus.Draft;
        public DateTime? SubmittedAt { get; private set; }
        public string? ApprovedBy { get; private set; }
        public DateTime? ApprovedAt { get; private set; }
        public string? RejectionReason { get; private set; }
        public string? CancelReason { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

        protected abstract string What { get; }

        protected void RequireDraft()
        {
            if (Status != CreditStatus.Draft) throw new SalesDomainException($"Only a draft {What} can be changed.");
        }

        protected void SetReason(string? reason) => Reason = DocumentRules.Reason(reason, $"make a {What}", 500);

        protected abstract bool HasLines { get; }

        public void Submit(DateTime now, string? by)
        {
            RequireDraft();
            if (!HasLines) throw new SalesDomainException("Enter a quantity on at least one line before submitting.");
            Status = CreditStatus.Submitted;
            SubmittedAt = now;
            RejectionReason = null;
            Touch(by);
        }

        /// <summary>Sent back to draft with a reason.</summary>
        public void Reject(string reason, string? by)
        {
            if (Status != CreditStatus.Submitted) throw new SalesDomainException($"Only a submitted {What} can be sent back.");
            RejectionReason = DocumentRules.Reason(reason, "send it back");
            Status = CreditStatus.Draft;
            SubmittedAt = null;
            Touch(by);
        }

        /// <summary>Maker-checker: the person who prepared it cannot approve it unless they hold <c>Sales.Approval.Self</c>.</summary>
        protected void MarkApproved(string? by, bool canSelfApprove, DateTime now)
        {
            if (Status != CreditStatus.Submitted) throw new SalesDomainException($"Only a submitted {What} can be approved.");
            DocumentRules.CheckApprover(CreatedBy, by, canSelfApprove);
            Status = CreditStatus.Approved;
            ApprovedBy = by;
            ApprovedAt = now;
            Touch(by);
        }

        public void Cancel(string reason, string? by)
        {
            if (Status is not (CreditStatus.Draft or CreditStatus.Submitted)) throw new SalesDomainException($"This {What} can no longer be cancelled.");
            CancelReason = DocumentRules.Reason(reason, "cancel");
            Status = CreditStatus.Cancelled;
            Touch(by);
        }

        protected void Touch(string? by)
        {
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }
    }

    public class SalesReturnLine : BaseEntity
    {
        public int SalesReturnId { get; set; }
        public int SalesInvoiceLineId { get; set; }
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string UnitCode { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        /// <summary>The cost the goods come back at: what they left with (from the order's deliveries).</summary>
        public decimal Cost { get; set; }
        public bool Stocked { get; set; }
    }

    /// <summary>
    /// Goods coming back from a customer against an invoice (<c>SR-</c>), into one warehouse. Approving it puts them back into stock at the cost
    /// they left with (on the server's date) and creates the approved credit note for the same lines, in one step.
    /// </summary>
    public class SalesReturn : CreditDocument
    {
        private readonly List<SalesReturnLine> _lines = new();

        private SalesReturn() { }

        public int WarehouseId { get; private set; }
        public DateTime ReturnDate { get; private set; }
        public DateTime? StockDate { get; private set; }
        public int? CreditNoteId { get; private set; }
        public IReadOnlyCollection<SalesReturnLine> Lines => _lines;
        public decimal TotalCost => _lines.Sum(l => l.Cost);
        protected override string What => "return";
        protected override bool HasLines => _lines.Count > 0;

        public static SalesReturn Create(string number, SalesInvoice invoice, int warehouseId, DateTime date, string? reason, DateTime today, string? by)
        {
            if (string.IsNullOrWhiteSpace(number)) throw new SalesDomainException("The return number is required.");
            if (invoice.Status != SalesInvoiceStatus.Posted) throw new SalesDomainException("Goods can be returned only against a posted invoice.");
            var r = new SalesReturn { Number = number, SalesInvoiceId = invoice.Id, CustomerId = invoice.CustomerId, CreatedBy = by };
            r.SetHeader(invoice, warehouseId, date, reason, today, by, creating: true);
            return r;
        }

        public void SetHeader(SalesInvoice invoice, int warehouseId, DateTime date, string? reason, DateTime today, string? by, bool creating = false)
        {
            if (!creating) RequireDraft();
            if (warehouseId <= 0) throw new SalesDomainException("Choose the warehouse the goods come back into.");
            if (date.Date > today.Date) throw new SalesDomainException("A return cannot be dated in the future.");
            if (date.Date < invoice.DocumentDate) throw new SalesDomainException("A return cannot be dated before its invoice.");
            WarehouseId = warehouseId;
            ReturnDate = date.Date;
            SetReason(reason);
            Touch(by);
        }

        /// <summary>Goods lines of the invoice not yet credited; zero quantities are left out. Costs are set on approval.</summary>
        public void SetLines(SalesInvoice invoice, IEnumerable<(int InvoiceLineId, decimal Quantity)> lines, string? by)
        {
            RequireDraft();
            var list = lines.Where(l => l.Quantity != 0).ToList();
            if (list.Count == 0) throw new SalesDomainException("Enter a quantity on at least one line.");
            if (list.Select(l => l.InvoiceLineId).Distinct().Count() != list.Count) throw new SalesDomainException("An invoice line can appear only once.");
            _lines.Clear();
            foreach (var (lineId, quantity) in list)
            {
                var il = invoice.Lines.FirstOrDefault(x => x.Id == lineId) ?? throw new SalesDomainException("A line is not on this invoice.");
                if (il.Kind == CatalogItemKind.Service) throw new SalesDomainException($"{il.ProductCode} is a service: credit it with a credit note.");
                if (quantity < 0) throw new SalesDomainException("A quantity cannot be negative.");
                if (quantity > il.Quantity - il.CreditedQuantity)
                    throw new SalesDomainException($"Only {il.Quantity - il.CreditedQuantity:0.####} of {il.ProductCode} is invoiced and not credited yet.");
                _lines.Add(new SalesReturnLine
                {
                    SalesInvoiceLineId = lineId, ProductId = il.ProductId, ProductCode = il.ProductCode, ProductName = il.ProductName,
                    UnitCode = il.UnitCode, Quantity = quantity, CreatedBy = by
                });
            }
            Touch(by);
        }

        public void Approve(string? by, bool canSelfApprove, DateTime stockDate, DateTime now)
        {
            MarkApproved(by, canSelfApprove, now);
            StockDate = stockDate.Date;
        }

        public void SetCost(int lineId, decimal cost, bool stocked)
        {
            var line = _lines.First(l => l.Id == lineId);
            if (cost < 0) throw new SalesDomainException("A cost cannot be negative.");
            line.Cost = cost;
            line.Stocked = stocked;
        }

        public void LinkCreditNote(int creditNoteId) => CreditNoteId = creditNoteId;
    }

    public class CreditNoteLine : SalesLine
    {
        public int CreditNoteId { get; set; }
        public int SalesInvoiceLineId { get; set; }
    }

    /// <summary>The VAT a credit note gives back under one code: the base credited and the VAT, at the rate the invoice charged.</summary>
    public class CreditNoteVat : BaseEntity
    {
        public int CreditNoteId { get; set; }
        public int VatCodeId { get; set; }
        public decimal RatePercent { get; set; }
        public decimal Base { get; set; }
        public decimal Amount { get; set; }
    }

    /// <summary>Part of a credit note used against an invoice: its own invoice when approved, other invoices later.</summary>
    public class CreditAllocation : BaseEntity
    {
        public int CreditNoteId { get; set; }
        public int SalesInvoiceId { get; set; }
        public decimal Amount { get; set; }
        public DateTime AppliedOn { get; set; }
    }

    /// <summary>
    /// Money given back to a customer against an invoice (<c>CN-</c>), for quantities of its lines at the invoice's prices and VAT
    /// (see <see cref="Services.CreditCalculator"/>). Made by a return's approval, or on its own (goods kept, a service not given). Once
    /// approved it first pays what its invoice still owes; the rest is the customer's credit, to match to other invoices.
    /// </summary>
    public class CreditNote : CreditDocument
    {
        private readonly List<CreditNoteLine> _lines = new();
        private readonly List<CreditNoteVat> _vat = new();
        private readonly List<CreditAllocation> _allocations = new();

        private CreditNote() { }

        public DateTime NoteDate { get; private set; }
        public int? SalesReturnId { get; private set; }
        public decimal Net { get; private set; }
        public decimal Vat { get; private set; }
        public decimal Total { get; private set; }
        public int? AccountingPartyId { get; private set; }
        public IReadOnlyCollection<CreditNoteLine> Lines => _lines;
        public IReadOnlyCollection<CreditNoteVat> VatLines => _vat;
        public IReadOnlyCollection<CreditAllocation> Allocations => _allocations;
        protected override string What => "credit note";
        protected override bool HasLines => _lines.Count > 0;

        /// <summary>The customer's credit from this note: approved and not used against an invoice.</summary>
        public decimal Unallocated => Status == CreditStatus.Approved ? Total - _allocations.Sum(a => a.Amount) : 0;

        public static CreditNote Create(string number, SalesInvoice invoice, DateTime date, string? reason, DateTime today, string? by, int? salesReturnId = null)
        {
            if (string.IsNullOrWhiteSpace(number)) throw new SalesDomainException("The credit note number is required.");
            if (invoice.Status != SalesInvoiceStatus.Posted) throw new SalesDomainException("A credit note can be made only against a posted invoice.");
            var c = new CreditNote { Number = number, SalesInvoiceId = invoice.Id, CustomerId = invoice.CustomerId, SalesReturnId = salesReturnId, CreatedBy = by };
            c.SetHeader(invoice, date, reason, today, by, creating: true);
            return c;
        }

        public void SetHeader(SalesInvoice invoice, DateTime date, string? reason, DateTime today, string? by, bool creating = false)
        {
            if (!creating) RequireDraft();
            if (SalesReturnId is not null && !creating) throw new SalesDomainException("A credit note made by a return is changed through the return.");
            if (date.Date > today.Date) throw new SalesDomainException("A credit note cannot be dated in the future.");
            if (date.Date < invoice.DocumentDate) throw new SalesDomainException("A credit note cannot be dated before its invoice.");
            NoteDate = date.Date;
            SetReason(reason);
            Touch(by);
        }

        /// <summary>The lines and VAT worked out by <see cref="Services.CreditCalculator"/>.</summary>
        public void SetLines(Services.CreditCalculation calc, string? by, bool force = false)
        {
            if (!force) RequireDraft();
            if (calc.Lines.Count == 0) throw new SalesDomainException("Enter a quantity on at least one line.");
            _lines.Clear();
            foreach (var (invoiceLineId, p) in calc.Lines)
            {
                var line = new CreditNoteLine { SalesInvoiceLineId = invoiceLineId };
                line.Apply(p, by);
                _lines.Add(line);
            }
            _vat.Clear();
            foreach (var v in calc.VatByCode)
                _vat.Add(new CreditNoteVat { VatCodeId = v.VatCodeId, RatePercent = v.RatePercent, Base = v.Base, Amount = v.Amount, CreatedBy = by });
            Net = calc.Net;
            Vat = calc.Vat;
            Total = calc.Net + calc.Vat;
            Touch(by);
        }

        /// <summary>A return's credit note is submitted and approved with the return (same maker and checker).</summary>
        public void ApproveWithReturn(SalesReturn r, int? accountingPartyId, DateTime now)
        {
            CreatedBy = r.CreatedBy;
            Submit(now, r.CreatedBy);
            Approve(r.ApprovedBy, canSelfApprove: true, accountingPartyId, now);
        }

        public void Approve(string? by, bool canSelfApprove, int? accountingPartyId, DateTime now)
        {
            MarkApproved(by, canSelfApprove, now);
            AccountingPartyId = accountingPartyId;
        }

        /// <summary>Uses part of the credit against a posted invoice of the same customer, on <paramref name="on"/>.</summary>
        public CreditAllocation Allocate(int invoiceId, decimal amount, DateTime on, string? by)
        {
            if (Status != CreditStatus.Approved) throw new SalesDomainException("Only an approved credit note can be used against an invoice.");
            if (amount <= 0) throw new SalesDomainException("A matched amount must be greater than zero.");
            if (decimal.Round(amount, 2) != amount) throw new SalesDomainException("A matched amount can have at most 2 decimals.");
            if (amount > Unallocated) throw new SalesDomainException($"The matches are more than the credit note has left ({Unallocated:N2}).");
            var a = new CreditAllocation { SalesInvoiceId = invoiceId, Amount = amount, AppliedOn = on.Date, CreatedBy = by };
            _allocations.Add(a);
            Touch(by);
            return a;
        }
    }
}
