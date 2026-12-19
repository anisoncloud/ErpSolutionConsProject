using Erp.Core;
using Erp.Modules.PurchaseInventory.Enums;

namespace Erp.Modules.PurchaseInventory.Entities
{
    public record IssueLineInput(int ProductId, decimal Quantity);

    /// <summary><paramref name="Quantity"/> is the change: positive adds stock, negative removes it. The cost matters only when adding.</summary>
    public record AdjustmentLineInput(int ProductId, decimal Quantity, decimal UnitCost);

    internal static class StockDocumentRules
    {
        public static DateTime Date(DateTime date, DateTime today)
        {
            if (date.Date > today.Date) throw new PiDomainException("The date cannot be in the future.");
            return date.Date;
        }

        public static string? Optional(string? text, string what, int max)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            if (text.Trim().Length > max) throw new PiDomainException($"{what} can be up to {max} characters.");
            return text.Trim();
        }

        public static void Products(IReadOnlyCollection<int> ids)
        {
            if (ids.Count == 0) throw new PiDomainException("Add at least one product.");
            if (ids.Any(i => i <= 0)) throw new PiDomainException("Choose a product on every line.");
            if (ids.Distinct().Count() != ids.Count) throw new PiDomainException("A product can appear only once on a document.");
        }
    }

    /// <summary>
    /// Goods taken out of a warehouse for use. Draft, posted (valued at the average cost of that moment), or reversed.
    /// <see cref="ProjectId"/> is the construction project that used them (soft link) and <see cref="WorkArea"/> where
    /// (e.g. "3rd floor slab"); the project's code becomes the cost center of the consumption entry.
    /// </summary>
    public class StockIssue : BaseEntity
    {
        private readonly List<StockIssueLine> _lines = new();

        private StockIssue() { }

        public string Number { get; private set; } = string.Empty;
        public int WarehouseId { get; private set; }
        public DateTime IssueDate { get; private set; }
        public string IssuedTo { get; private set; } = string.Empty;
        public string? Purpose { get; private set; }
        public int? ProjectId { get; private set; }
        public string? WorkArea { get; private set; }
        public StockIssueStatus Status { get; private set; } = StockIssueStatus.Draft;
        public string? PostedBy { get; private set; }
        public DateTime? PostedAt { get; private set; }
        public string? CancelReason { get; private set; }
        public string? ReversalReason { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();
        public IReadOnlyCollection<StockIssueLine> Lines => _lines;

        public static StockIssue Create(string number, int warehouseId, DateTime issueDate, string issuedTo, string? purpose, DateTime today, string? by,
            int? projectId = null, string? workArea = null)
        {
            if (string.IsNullOrWhiteSpace(number)) throw new PiDomainException("The issue number is required.");
            var issue = new StockIssue { Number = number, CreatedBy = by };
            issue.SetHeader(warehouseId, issueDate, issuedTo, purpose, today, by, projectId, workArea);
            return issue;
        }

        private void RequireDraft()
        {
            if (Status != StockIssueStatus.Draft) throw new PiDomainException("Only a draft issue can be changed.");
        }

        public void SetHeader(int warehouseId, DateTime issueDate, string issuedTo, string? purpose, DateTime today, string? by,
            int? projectId = null, string? workArea = null)
        {
            RequireDraft();
            if (warehouseId <= 0) throw new PiDomainException("Choose a warehouse.");
            var to = StockDocumentRules.Optional(issuedTo, "Issued to", 100) ?? throw new PiDomainException("Say who the goods are issued to.");
            IssueDate = StockDocumentRules.Date(issueDate, today);
            Purpose = StockDocumentRules.Optional(purpose, "The purpose", 500);
            WarehouseId = warehouseId;
            IssuedTo = to;
            ProjectId = projectId is > 0 ? projectId : null;
            WorkArea = StockDocumentRules.Optional(workArea, "The work area", 100);
            Touch(by);
        }

        public void SetLines(IEnumerable<IssueLineInput> lines, string? by)
        {
            RequireDraft();
            var list = lines.ToList();
            StockDocumentRules.Products(list.Select(l => l.ProductId).ToList());
            if (list.Any(l => l.Quantity <= 0)) throw new PiDomainException("Every quantity must be greater than zero.");
            foreach (var gone in _lines.Where(e => list.All(l => l.ProductId != e.ProductId)).ToList()) _lines.Remove(gone);
            foreach (var l in list)
            {
                var existing = _lines.FirstOrDefault(e => e.ProductId == l.ProductId);
                if (existing is null) _lines.Add(new StockIssueLine { ProductId = l.ProductId, Quantity = l.Quantity, CreatedBy = by });
                else existing.Quantity = l.Quantity;
            }
            Touch(by);
        }

        public void MarkPosted(string? by, DateTime now)
        {
            RequireDraft();
            if (_lines.Count == 0) throw new PiDomainException("Add at least one product before posting.");
            Status = StockIssueStatus.Posted;
            PostedBy = by;
            PostedAt = now;
            Touch(by);
        }

        public void Cancel(string reason, string? by)
        {
            RequireDraft();
            CancelReason = Rules.Reason(reason, "cancel");
            Status = StockIssueStatus.Cancelled;
            Touch(by);
        }

        public void MarkReversed(string reason, string? by)
        {
            if (Status != StockIssueStatus.Posted) throw new PiDomainException("Only a posted issue can be reversed.");
            ReversalReason = Rules.Reason(reason, "reverse the issue");
            Status = StockIssueStatus.Reversed;
            Touch(by);
        }

        private void Touch(string? by) { UpdatedBy = by; UpdatedAt = DateTime.UtcNow; }
    }

    public class StockIssueLine : BaseEntity
    {
        public int IssueId { get; set; }
        public int ProductId { get; set; }
        public decimal Quantity { get; set; }
        /// <summary>Filled in at posting: the average cost the goods left at.</summary>
        public decimal UnitCost { get; set; }
        public decimal Value { get; set; }
    }

    /// <summary>
    /// A correction of stock (count differences, damage, opening stock). It changes nothing until someone other than the
    /// preparer approves it, which posts it. A posted adjustment is corrected with another adjustment.
    /// </summary>
    public class StockAdjustment : BaseEntity
    {
        private readonly List<StockAdjustmentLine> _lines = new();

        private StockAdjustment() { }

        public string Number { get; private set; } = string.Empty;
        public int WarehouseId { get; private set; }
        public DateTime AdjustmentDate { get; private set; }
        public string Reason { get; private set; } = string.Empty;
        public StockAdjustmentStatus Status { get; private set; } = StockAdjustmentStatus.Draft;
        public DateTime? SubmittedAt { get; private set; }
        public string? ApprovedBy { get; private set; }
        public DateTime? ApprovedAt { get; private set; }
        public string? RejectionReason { get; private set; }
        public string? CancelReason { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();
        public IReadOnlyCollection<StockAdjustmentLine> Lines => _lines;

        public static StockAdjustment Create(string number, int warehouseId, DateTime date, string reason, DateTime today, string? by)
        {
            if (string.IsNullOrWhiteSpace(number)) throw new PiDomainException("The adjustment number is required.");
            var adjustment = new StockAdjustment { Number = number, CreatedBy = by };
            adjustment.SetHeader(warehouseId, date, reason, today, by);
            return adjustment;
        }

        private void RequireDraft()
        {
            if (Status != StockAdjustmentStatus.Draft) throw new PiDomainException("Only a draft adjustment can be changed.");
        }

        public void SetHeader(int warehouseId, DateTime date, string reason, DateTime today, string? by)
        {
            RequireDraft();
            if (warehouseId <= 0) throw new PiDomainException("Choose a warehouse.");
            var why = Rules.Reason(reason, "adjust stock");
            AdjustmentDate = StockDocumentRules.Date(date, today);
            WarehouseId = warehouseId;
            Reason = why;
            Touch(by);
        }

        public void SetLines(IEnumerable<AdjustmentLineInput> lines, string? by)
        {
            RequireDraft();
            var list = lines.ToList();
            StockDocumentRules.Products(list.Select(l => l.ProductId).ToList());
            if (list.Any(l => l.Quantity == 0)) throw new PiDomainException("A change of zero does nothing. Enter a positive or negative quantity.");
            if (list.Any(l => l.UnitCost < 0)) throw new PiDomainException("A cost cannot be negative.");
            foreach (var gone in _lines.Where(e => list.All(l => l.ProductId != e.ProductId)).ToList()) _lines.Remove(gone);
            foreach (var l in list)
            {
                var cost = l.Quantity > 0 ? l.UnitCost : 0;   // removals leave at the average, decided at posting
                var existing = _lines.FirstOrDefault(e => e.ProductId == l.ProductId);
                if (existing is null) _lines.Add(new StockAdjustmentLine { ProductId = l.ProductId, Quantity = l.Quantity, UnitCost = cost, CreatedBy = by });
                else { existing.Quantity = l.Quantity; existing.UnitCost = cost; }
            }
            Touch(by);
        }

        public void Submit(string? by, DateTime now)
        {
            RequireDraft();
            if (_lines.Count == 0) throw new PiDomainException("Add at least one product before submitting.");
            Status = StockAdjustmentStatus.Submitted;
            SubmittedAt = now;
            RejectionReason = null;
            Touch(by);
        }

        /// <summary>Approval is posting: the caller writes the stock movements in the same transaction.</summary>
        public void Approve(string? by, bool canSelfApprove, DateTime now)
        {
            if (Status != StockAdjustmentStatus.Submitted) throw new PiDomainException("Only a submitted adjustment can be approved.");
            Rules.CheckApprover(CreatedBy, by, canSelfApprove);
            Status = StockAdjustmentStatus.Posted;
            ApprovedBy = by;
            ApprovedAt = now;
            Touch(by);
        }

        public void Reject(string reason, string? by)
        {
            if (Status != StockAdjustmentStatus.Submitted) throw new PiDomainException("Only a submitted adjustment can be sent back.");
            RejectionReason = Rules.Reason(reason, "send it back");
            Status = StockAdjustmentStatus.Draft;
            SubmittedAt = null;
            Touch(by);
        }

        public void Cancel(string reason, string? by)
        {
            if (Status is not (StockAdjustmentStatus.Draft or StockAdjustmentStatus.Submitted))
                throw new PiDomainException("This adjustment can no longer be cancelled.");
            CancelReason = Rules.Reason(reason, "cancel");
            Status = StockAdjustmentStatus.Cancelled;
            Touch(by);
        }

        private void Touch(string? by) { UpdatedBy = by; UpdatedAt = DateTime.UtcNow; }
    }

    public class StockAdjustmentLine : BaseEntity
    {
        public int AdjustmentId { get; set; }
        public int ProductId { get; set; }
        /// <summary>Signed change.</summary>
        public decimal Quantity { get; set; }
        public decimal UnitCost { get; set; }
        /// <summary>Signed value, filled in at posting.</summary>
        public decimal Value { get; set; }
    }
}
