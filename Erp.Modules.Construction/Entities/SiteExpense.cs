using Erp.Core;
using Erp.Modules.Construction.Enums;

namespace Erp.Modules.Construction.Entities
{
    /// <summary>A kind of site cost (labour payment, tips, tea and snacks, ...) and the Accounting expense account it goes to.</summary>
    public class ExpenseHead : BaseEntity
    {
        private ExpenseHead() { }

        public string Name { get; private set; } = string.Empty;
        public string AccountCode { get; private set; } = string.Empty;
        public string? Description { get; private set; }

        public static ExpenseHead Create(string name, string accountCode, string? description, string? by)
        {
            var head = new ExpenseHead { CreatedBy = by };
            head.Update(name, accountCode, description, true, by);
            return head;
        }

        public void Update(string name, string accountCode, string? description, bool active, string? by)
        {
            Name = Text.Required(name, "The name", 100);
            AccountCode = Text.Required(accountCode, "The expense account", 50);
            Description = Text.Optional(description, "The description", 300);
            IsActive = active;
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }
    }

    public record SiteExpenseLineInput(int ExpenseHeadId, decimal Amount, string? PaidTo = null, string? Description = null,
        decimal? Quantity = null, string? Unit = null);

    /// <summary>
    /// Money spent on a project's site and paid at once: labour payments, tips, tea and water, carrying, small items that are not
    /// kept in stock. Draft, then posted (which sends a draft journal to Accounting: Dr each head's account with the project as
    /// cost center, Cr the cash or bank account), cancelled, or reversed (only once Accounting no longer holds its voucher).
    /// </summary>
    public class SiteExpense : BaseEntity
    {
        public const int MaxLines = 100;
        private readonly List<SiteExpenseLine> _lines = new();

        private SiteExpense() { }

        public string Number { get; private set; } = string.Empty;
        public DateTime ExpenseDate { get; private set; }
        public int ProjectId { get; private set; }
        public string PaymentAccountCode { get; private set; } = string.Empty;
        public string? Notes { get; private set; }
        public SiteExpenseStatus Status { get; private set; } = SiteExpenseStatus.Draft;
        public string? PostedBy { get; private set; }
        public DateTime? PostedAt { get; private set; }
        public string? CancelReason { get; private set; }
        public string? ReversalReason { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();
        public IReadOnlyCollection<SiteExpenseLine> Lines => _lines;

        public decimal Total => _lines.Sum(l => l.Amount);

        public static SiteExpense Create(string number, DateTime date, int projectId, string paymentAccountCode, string? notes, DateTime today, string? by)
        {
            if (string.IsNullOrWhiteSpace(number)) throw new ConstructionDomainException("The expense number is required.");
            var expense = new SiteExpense { Number = number, CreatedBy = by };
            expense.SetHeader(date, projectId, paymentAccountCode, notes, today, by);
            return expense;
        }

        private void RequireDraft()
        {
            if (Status != SiteExpenseStatus.Draft) throw new ConstructionDomainException("Only a draft expense can be changed.");
        }

        public void SetHeader(DateTime date, int projectId, string paymentAccountCode, string? notes, DateTime today, string? by)
        {
            RequireDraft();
            if (projectId <= 0) throw new ConstructionDomainException("Choose the project.");
            if (date.Date > today.Date) throw new ConstructionDomainException("The date cannot be in the future.");
            ExpenseDate = date.Date;
            ProjectId = projectId;
            PaymentAccountCode = Text.Required(paymentAccountCode, "The cash or bank account paid from", 50);
            Notes = Text.Optional(notes, "The notes", 500);
            Touch(by);
        }

        public void SetLines(IEnumerable<SiteExpenseLineInput> lines, string? by)
        {
            RequireDraft();
            var list = lines.ToList();
            if (list.Count == 0) throw new ConstructionDomainException("Add at least one expense line.");
            if (list.Count > MaxLines) throw new ConstructionDomainException($"An expense can have up to {MaxLines} lines.");
            if (list.Any(l => l.ExpenseHeadId <= 0)) throw new ConstructionDomainException("Choose the kind of expense on every line.");
            if (list.Any(l => l.Amount <= 0)) throw new ConstructionDomainException("Every amount must be greater than zero.");
            if (list.Any(l => l.Quantity is < 0)) throw new ConstructionDomainException("A quantity cannot be negative.");

            _lines.Clear();
            var n = 0;
            foreach (var l in list)
                _lines.Add(new SiteExpenseLine
                {
                    LineNo = ++n, ExpenseHeadId = l.ExpenseHeadId, Amount = Math.Round(l.Amount, 2, MidpointRounding.AwayFromZero),
                    PaidTo = Text.Optional(l.PaidTo, "Paid to", 150), Description = Text.Optional(l.Description, "A description", 300),
                    Quantity = l.Quantity is 0 ? null : l.Quantity, Unit = Text.Optional(l.Unit, "A unit", 20), CreatedBy = by
                });
            Touch(by);
        }

        public void MarkPosted(string? by, DateTime now)
        {
            RequireDraft();
            if (_lines.Count == 0) throw new ConstructionDomainException("Add at least one expense line before posting.");
            Status = SiteExpenseStatus.Posted;
            PostedBy = by;
            PostedAt = now;
            Touch(by);
        }

        public void Cancel(string reason, string? by)
        {
            RequireDraft();
            CancelReason = Text.Reason(reason, "cancel");
            Status = SiteExpenseStatus.Cancelled;
            Touch(by);
        }

        public void MarkReversed(string reason, string? by)
        {
            if (Status != SiteExpenseStatus.Posted) throw new ConstructionDomainException("Only a posted expense can be reversed.");
            ReversalReason = Text.Reason(reason, "reverse the expense");
            Status = SiteExpenseStatus.Reversed;
            Touch(by);
        }

        private void Touch(string? by) { UpdatedBy = by; UpdatedAt = DateTime.UtcNow; }
    }

    public class SiteExpenseLine : BaseEntity
    {
        public int ExpenseId { get; set; }
        public int LineNo { get; set; }
        public int ExpenseHeadId { get; set; }
        /// <summary>Who was paid, e.g. a labour sardar or a tea stall.</summary>
        public string? PaidTo { get; set; }
        public string? Description { get; set; }
        /// <summary>Optional count, e.g. 12 labourers or 3 trips.</summary>
        public decimal? Quantity { get; set; }
        public string? Unit { get; set; }
        public decimal Amount { get; set; }
    }

    /// <summary>Gap-free document numbers per kind and year (EXP-2026-0001).</summary>
    public class ConstructionSequence : BaseEntity
    {
        public string Key { get; set; } = string.Empty;
        public int Year { get; set; }
        public int LastNumber { get; set; }
    }

    internal static class Text
    {
        public static string Required(string? text, string what, int max) =>
            Optional(text, what, max) ?? throw new ConstructionDomainException($"{what} is required.");

        public static string? Optional(string? text, string what, int max)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var t = text.Trim();
            if (t.Length > max) throw new ConstructionDomainException($"{what} can be up to {max} characters.");
            return t;
        }

        public static string Reason(string? reason, string what)
        {
            var r = (reason ?? "").Trim();
            if (r.Length < 3) throw new ConstructionDomainException($"A reason is required to {what}.");
            if (r.Length > 300) throw new ConstructionDomainException("The reason can be up to 300 characters.");
            return r;
        }
    }
}
