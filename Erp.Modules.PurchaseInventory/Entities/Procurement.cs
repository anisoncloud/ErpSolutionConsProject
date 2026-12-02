using Erp.Core;
using Erp.Modules.PurchaseInventory.Enums;

namespace Erp.Modules.PurchaseInventory.Entities
{
    public record RfqLineInput(int ProductId, decimal Quantity, string? Specification);

    public record QuotationLineInput(int RfqLineId, decimal UnitPrice, decimal Quantity, string? Remarks);

    public record QuotationInput(
        string? Reference, DateTime QuotationDate, DateTime? ValidUntil, int PaymentTermsDays, int LeadTimeDays,
        string? Notes, IReadOnlyList<QuotationLineInput> Lines);

    /// <summary>
    /// A request for quotation: what we want to buy, from which suppliers. Lines and invited suppliers can change only
    /// while it is a draft. Quotations are recorded while it is sent; one is awarded, which ends the RFQ.
    /// </summary>
    public class Rfq : BaseEntity
    {
        private readonly List<RfqLine> _lines = new();
        private readonly List<RfqSupplier> _suppliers = new();
        private readonly List<SupplierQuotation> _quotations = new();

        private Rfq() { }

        public string Number { get; private set; } = string.Empty;
        public string Title { get; private set; } = string.Empty;
        public string? Description { get; private set; }
        public DateTime? IssueDate { get; private set; }
        public DateTime ResponseDueDate { get; private set; }
        public RfqStatus Status { get; private set; } = RfqStatus.Draft;
        public int? AwardedQuotationId { get; private set; }
        public string? AwardReason { get; private set; }
        public string? AwardedBy { get; private set; }
        public DateTime? AwardedAt { get; private set; }
        public string? CancelReason { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

        public IReadOnlyCollection<RfqLine> Lines => _lines;
        public IReadOnlyCollection<RfqSupplier> Suppliers => _suppliers;
        public IReadOnlyCollection<SupplierQuotation> Quotations => _quotations;

        public static Rfq Create(string number, string title, string? description, DateTime responseDueDate, DateTime today, string? by)
        {
            if (string.IsNullOrWhiteSpace(number)) throw new PiDomainException("The RFQ number is required.");
            var rfq = new Rfq { Number = number, CreatedBy = by };
            rfq.SetHeader(title, description, responseDueDate, today, by, creating: true);
            return rfq;
        }

        private void RequireDraft()
        {
            if (Status != RfqStatus.Draft) throw new PiDomainException("Only a draft RFQ can be changed.");
        }

        public void SetHeader(string title, string? description, DateTime responseDueDate, DateTime today, string? by, bool creating = false)
        {
            if (!creating) RequireDraft();
            var t = (title ?? "").Trim();
            if (t.Length == 0 || t.Length > 150) throw new PiDomainException("The RFQ title is required (up to 150 characters).");
            if (description?.Length > 1000) throw new PiDomainException("The description can be up to 1000 characters.");
            if (responseDueDate.Date < today.Date) throw new PiDomainException("The response due date cannot be in the past.");
            Title = t;
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
            ResponseDueDate = responseDueDate.Date;
            Touch(by);
        }

        /// <summary>Replaces the lines. The products must be distinct and every quantity positive.</summary>
        public void SetLines(IEnumerable<RfqLineInput> lines, string? by)
        {
            RequireDraft();
            var list = lines.ToList();
            if (list.Count == 0) throw new PiDomainException("Add at least one product to the RFQ.");
            if (list.Select(l => l.ProductId).Distinct().Count() != list.Count) throw new PiDomainException("A product can appear only once on an RFQ.");
            foreach (var l in list)
            {
                if (l.ProductId <= 0) throw new PiDomainException("Choose a product on every line.");
                if (l.Quantity <= 0) throw new PiDomainException("Every quantity must be greater than zero.");
                if (l.Specification?.Length > 300) throw new PiDomainException("A specification can be up to 300 characters.");
            }
            // Keep the rows of products that stay, so their ids do not change; drop the rest; add the new ones.
            foreach (var gone in _lines.Where(e => list.All(l => l.ProductId != e.ProductId)).ToList()) _lines.Remove(gone);
            foreach (var l in list)
            {
                var spec = string.IsNullOrWhiteSpace(l.Specification) ? null : l.Specification.Trim();
                var existing = _lines.FirstOrDefault(e => e.ProductId == l.ProductId);
                if (existing is null) _lines.Add(new RfqLine { ProductId = l.ProductId, Quantity = l.Quantity, Specification = spec, CreatedBy = by });
                else { existing.Quantity = l.Quantity; existing.Specification = spec; }
            }
            Touch(by);
        }

        public void SetSuppliers(IEnumerable<int> supplierIds, string? by)
        {
            RequireDraft();
            var ids = supplierIds.Where(i => i > 0).Distinct().ToList();
            if (ids.Count == 0) throw new PiDomainException("Invite at least one supplier.");
            foreach (var gone in _suppliers.Where(s => !ids.Contains(s.SupplierId)).ToList()) _suppliers.Remove(gone);
            foreach (var id in ids.Where(i => _suppliers.All(s => s.SupplierId != i)))
                _suppliers.Add(new RfqSupplier { SupplierId = id, CreatedBy = by });
            Touch(by);
        }

        public void Send(DateTime today, string? by)
        {
            RequireDraft();
            if (_lines.Count == 0) throw new PiDomainException("Add at least one product before sending.");
            if (_suppliers.Count == 0) throw new PiDomainException("Invite at least one supplier before sending.");
            if (ResponseDueDate.Date < today.Date) throw new PiDomainException("The response due date has passed. Change it before sending.");
            Status = RfqStatus.Sent;
            IssueDate = today.Date;
            Touch(by);
        }

        /// <summary>Stops taking new quotations. Existing ones can still be negotiated and one can be awarded.</summary>
        public void Close(string? by)
        {
            if (Status != RfqStatus.Sent) throw new PiDomainException("Only a sent RFQ can be closed.");
            Status = RfqStatus.Closed;
            Touch(by);
        }

        public void Cancel(string reason, string? by)
        {
            if (Status is RfqStatus.Awarded or RfqStatus.Cancelled) throw new PiDomainException("This RFQ can no longer be cancelled.");
            if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3) throw new PiDomainException("A reason is required to cancel.");
            if (reason.Length > 300) throw new PiDomainException("The reason can be up to 300 characters.");
            Status = RfqStatus.Cancelled;
            CancelReason = reason.Trim();
            Touch(by);
        }

        // ---------------------------------------------------------------- quotations

        private bool AcceptsQuotationChanges => Status is RfqStatus.Sent or RfqStatus.Closed;

        public SupplierQuotation RecordQuotation(int supplierId, QuotationInput input, DateTime today, string? by)
        {
            if (Status != RfqStatus.Sent) throw new PiDomainException("Quotations can be recorded only while the RFQ is sent and open.");
            if (_suppliers.All(s => s.SupplierId != supplierId)) throw new PiDomainException("This supplier was not invited to the RFQ.");
            if (_quotations.Any(q => q.SupplierId == supplierId)) throw new PiDomainException("This supplier already has a quotation. Edit it instead.");
            var q = new SupplierQuotation { SupplierId = supplierId, CreatedBy = by };
            Apply(q, input, today, by);
            _quotations.Add(q);
            q.AddNote("Quotation received.", by, isSystem: true);
            return q;
        }

        /// <summary>Changes a quotation (negotiated price, new validity). A change of total is written to the negotiation log.</summary>
        public void ReviseQuotation(int quotationId, QuotationInput input, DateTime today, string? by)
        {
            if (!AcceptsQuotationChanges) throw new PiDomainException("This RFQ no longer accepts changes to quotations.");
            var q = _quotations.FirstOrDefault(x => x.Id == quotationId) ?? throw new PiDomainException("The quotation was not found.");
            if (q.Status != QuotationStatus.Received) throw new PiDomainException("Only an open quotation can be changed.");
            var before = q.Total;
            Apply(q, input, today, by);
            if (q.Total != before)
                q.AddNote($"Prices revised: total {before:N2} to {q.Total:N2}.", by, isSystem: true);
        }

        public void AddNegotiationNote(int quotationId, string text, string? by)
        {
            if (!AcceptsQuotationChanges) throw new PiDomainException("This RFQ no longer accepts negotiation notes.");
            var q = _quotations.FirstOrDefault(x => x.Id == quotationId) ?? throw new PiDomainException("The quotation was not found.");
            q.AddNote(text, by, isSystem: false);
        }

        private void Apply(SupplierQuotation q, QuotationInput input, DateTime today, string? by)
        {
            if (input.Lines is null || input.Lines.Count == 0) throw new PiDomainException("Enter a price for at least one product.");
            if (input.Lines.Select(l => l.RfqLineId).Distinct().Count() != input.Lines.Count) throw new PiDomainException("A product can be quoted only once.");
            foreach (var l in input.Lines)
            {
                if (_lines.All(r => r.Id != l.RfqLineId)) throw new PiDomainException("A quoted line does not belong to this RFQ.");
                if (l.UnitPrice <= 0) throw new PiDomainException("Every quoted price must be greater than zero.");
                if (l.Quantity <= 0) throw new PiDomainException("Every quoted quantity must be greater than zero.");
                if (l.Remarks?.Length > 300) throw new PiDomainException("A remark can be up to 300 characters.");
            }
            if (input.Reference?.Length > 60) throw new PiDomainException("The supplier reference can be up to 60 characters.");
            if (input.Notes?.Length > 1000) throw new PiDomainException("The notes can be up to 1000 characters.");
            if (input.PaymentTermsDays is < 0 or > 365 || input.LeadTimeDays is < 0 or > 365) throw new PiDomainException("Payment terms and lead time must be between 0 and 365 days.");
            if (input.ValidUntil is DateTime v && v.Date < input.QuotationDate.Date) throw new PiDomainException("The quotation cannot be valid before its own date.");

            q.Reference = string.IsNullOrWhiteSpace(input.Reference) ? null : input.Reference.Trim();
            q.QuotationDate = input.QuotationDate.Date;
            q.ValidUntil = input.ValidUntil?.Date;
            q.PaymentTermsDays = input.PaymentTermsDays;
            q.LeadTimeDays = input.LeadTimeDays;
            q.Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();
            q.ReplaceLines(input.Lines, by);
            q.UpdatedBy = by;
            q.UpdatedAt = DateTime.UtcNow;
        }

        // --------------------------------------------------------------------- award

        /// <summary>Selects one quotation. The others are rejected and the RFQ is closed for good. A reason is always required.</summary>
        public void Award(int quotationId, string reason, DateTime today, string? by)
        {
            if (!AcceptsQuotationChanges) throw new PiDomainException("Only a sent or closed RFQ can be awarded.");
            if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3) throw new PiDomainException("Say why this supplier was selected.");
            if (reason.Length > 500) throw new PiDomainException("The reason can be up to 500 characters.");
            var winner = _quotations.FirstOrDefault(q => q.Id == quotationId) ?? throw new PiDomainException("The quotation was not found.");
            if (winner.Status != QuotationStatus.Received) throw new PiDomainException("This quotation cannot be awarded.");
            if (!winner.CoversAllLines(_lines)) throw new PiDomainException("This quotation does not cover every product on the RFQ.");
            if (winner.ValidUntil is DateTime v && v.Date < today.Date)
                throw new PiDomainException($"This quotation expired on {v:yyyy-MM-dd}. Ask the supplier to extend it and update the validity first.");

            foreach (var q in _quotations)
                q.Status = q.Id == quotationId ? QuotationStatus.Awarded : QuotationStatus.Rejected;
            AwardedQuotationId = quotationId;
            AwardReason = reason.Trim();
            AwardedBy = by;
            AwardedAt = DateTime.UtcNow;
            Status = RfqStatus.Awarded;
            Touch(by);
        }

        private void Touch(string? by)
        {
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }
    }

    public class RfqLine : BaseEntity
    {
        public int RfqId { get; set; }
        public int ProductId { get; set; }
        public decimal Quantity { get; set; }
        public string? Specification { get; set; }
    }

    /// <summary>An invited supplier. The supplier is an Accounting party (soft link, no foreign key across modules).</summary>
    public class RfqSupplier : BaseEntity
    {
        public int RfqId { get; set; }
        public int SupplierId { get; set; }
    }

    public class SupplierQuotation : BaseEntity
    {
        private readonly List<QuotationLine> _lines = new();
        private readonly List<NegotiationNote> _notes = new();

        public int RfqId { get; set; }
        public int SupplierId { get; set; }
        public string? Reference { get; set; }
        public DateTime QuotationDate { get; set; }
        public DateTime? ValidUntil { get; set; }
        public int PaymentTermsDays { get; set; }
        public int LeadTimeDays { get; set; }
        public string? Notes { get; set; }
        public QuotationStatus Status { get; set; } = QuotationStatus.Received;

        public IReadOnlyCollection<QuotationLine> Lines => _lines;
        public IReadOnlyCollection<NegotiationNote> NegotiationNotes => _notes;

        public decimal Total => _lines.Sum(l => l.Total);

        public bool CoversAllLines(IEnumerable<RfqLine> rfqLines) => rfqLines.All(r => _lines.Any(l => l.RfqLineId == r.Id));

        internal void ReplaceLines(IReadOnlyList<QuotationLineInput> inputs, string? by)
        {
            foreach (var gone in _lines.Where(e => inputs.All(i => i.RfqLineId != e.RfqLineId)).ToList()) _lines.Remove(gone);
            foreach (var i in inputs)
            {
                var remarks = string.IsNullOrWhiteSpace(i.Remarks) ? null : i.Remarks.Trim();
                var existing = _lines.FirstOrDefault(e => e.RfqLineId == i.RfqLineId);
                if (existing is null) _lines.Add(new QuotationLine { RfqLineId = i.RfqLineId, UnitPrice = i.UnitPrice, Quantity = i.Quantity, Remarks = remarks, CreatedBy = by });
                else { existing.UnitPrice = i.UnitPrice; existing.Quantity = i.Quantity; existing.Remarks = remarks; }
            }
        }

        internal void AddNote(string text, string? by, bool isSystem)
        {
            var t = (text ?? "").Trim();
            if (t.Length == 0 || t.Length > 1000) throw new PiDomainException("A negotiation note is required (up to 1000 characters).");
            _notes.Add(new NegotiationNote { Text = t, IsSystem = isSystem, CreatedBy = by });
        }
    }

    public class QuotationLine : BaseEntity
    {
        public int QuotationId { get; set; }
        public int RfqLineId { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal Quantity { get; set; }
        public string? Remarks { get; set; }
        public decimal Total => Math.Round(UnitPrice * Quantity, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>One entry of the negotiation log: a person's note or an automatic record (received, price revised).</summary>
    public class NegotiationNote : BaseEntity
    {
        public int QuotationId { get; set; }
        public string Text { get; set; } = string.Empty;
        public bool IsSystem { get; set; }
    }

    /// <summary>Last number used per document type and year. Numbers are taken inside the saving transaction, so they have no gaps.</summary>
    public class PiSequence : BaseEntity
    {
        public string Key { get; set; } = string.Empty;
        public int Year { get; set; }
        public int LastNumber { get; set; }
        public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    }
}
