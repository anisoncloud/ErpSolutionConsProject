using Erp.Core;
using Erp.Modules.Construction.Enums;

namespace Erp.Modules.Construction.Entities
{
    public record SalaryLineInput(int? EmployeeId, string Name, string? Designation, decimal Gross, decimal AdvanceDeduction, decimal OtherDeduction,
        string? Remarks = null);

    /// <summary>
    /// A project's salary for one month (guards, engineers, site staff), paid from one cash or bank account. One live sheet per
    /// project and month. Posting sends the journal: Dr site staff salary (gross − other deductions, project as cost center),
    /// Cr staff advances (advances deducted), Cr cash or bank (net paid).
    /// </summary>
    public class SalarySheet : BaseEntity
    {
        public const int MaxLines = 200;
        private readonly List<SalarySheetLine> _lines = new();

        private SalarySheet() { }

        public string Number { get; private set; } = string.Empty;
        public int ProjectId { get; private set; }
        public int Year { get; private set; }
        public int Month { get; private set; }
        public DateTime PaymentDate { get; private set; }
        public string PaymentAccountCode { get; private set; } = string.Empty;
        public string? Notes { get; private set; }
        public SalarySheetStatus Status { get; private set; } = SalarySheetStatus.Draft;
        public string? PostedBy { get; private set; }
        public DateTime? PostedAt { get; private set; }
        public string? CancelReason { get; private set; }
        public string? ReversalReason { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();
        public IReadOnlyCollection<SalarySheetLine> Lines => _lines;

        public decimal Gross => _lines.Sum(l => l.Gross);
        public decimal AdvanceDeducted => _lines.Sum(l => l.AdvanceDeduction);
        public decimal OtherDeducted => _lines.Sum(l => l.OtherDeduction);
        public decimal Net => _lines.Sum(l => l.Net);
        public string Period => new DateTime(Year, Month, 1).ToString("MMMM yyyy");

        public static SalarySheet Create(string number, int projectId, int year, int month, DateTime paymentDate, string paymentAccountCode, string? notes,
            DateTime today, string? by)
        {
            if (string.IsNullOrWhiteSpace(number)) throw new ConstructionDomainException("The sheet number is required.");
            if (projectId <= 0) throw new ConstructionDomainException("Choose the project.");
            if (year < 2000 || year > 2100 || month < 1 || month > 12) throw new ConstructionDomainException("Choose the month.");
            var sheet = new SalarySheet { Number = number, ProjectId = projectId, Year = year, Month = month, CreatedBy = by };
            sheet.SetHeader(paymentDate, paymentAccountCode, notes, today, by);
            return sheet;
        }

        private void RequireDraft()
        {
            if (Status != SalarySheetStatus.Draft) throw new ConstructionDomainException("Only a draft salary sheet can be changed.");
        }

        public void SetHeader(DateTime paymentDate, string paymentAccountCode, string? notes, DateTime today, string? by)
        {
            RequireDraft();
            if (paymentDate.Date > today.Date) throw new ConstructionDomainException("The payment date cannot be in the future.");
            if (paymentDate.Date < new DateTime(Year, Month, 1)) throw new ConstructionDomainException("The salary of a month is paid in that month or later.");
            PaymentDate = paymentDate.Date;
            PaymentAccountCode = Text.Required(paymentAccountCode, "The cash or bank account paid from", 50);
            Notes = Text.Optional(notes, "The notes", 500);
            Touch(by);
        }

        public void SetLines(IEnumerable<SalaryLineInput> lines, string? by)
        {
            RequireDraft();
            var list = lines.ToList();
            if (list.Count == 0) throw new ConstructionDomainException("Add at least one person to the sheet.");
            if (list.Count > MaxLines) throw new ConstructionDomainException($"A sheet can have up to {MaxLines} people.");
            var seenEmployees = new HashSet<int>();
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _lines.Clear();
            var n = 0;
            foreach (var l in list)
            {
                var name = Text.Required(l.Name, "Every person's name", 150);
                if (l.EmployeeId is int e ? !seenEmployees.Add(e) : !seenNames.Add(name))
                    throw new ConstructionDomainException($"{name} is on the sheet twice.");
                if (l.Gross < 0 || l.AdvanceDeduction < 0 || l.OtherDeduction < 0) throw new ConstructionDomainException($"{name}: amounts cannot be negative.");
                var gross = Round(l.Gross);
                var advance = Round(l.AdvanceDeduction);
                var other = Round(l.OtherDeduction);
                if (gross == 0) throw new ConstructionDomainException($"{name}: enter the salary.");
                if (advance + other > gross) throw new ConstructionDomainException($"{name}: the deductions are more than the salary.");
                _lines.Add(new SalarySheetLine
                {
                    LineNo = ++n, EmployeeId = l.EmployeeId is > 0 ? l.EmployeeId : null, Name = name,
                    Designation = Text.Optional(l.Designation, "A designation", 100), Gross = gross, AdvanceDeduction = advance, OtherDeduction = other,
                    Net = gross - advance - other, Remarks = Text.Optional(l.Remarks, "A remark", 200), CreatedBy = by
                });
            }
            Touch(by);
        }

        private static decimal Round(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

        public void MarkPosted(string? by, DateTime now)
        {
            RequireDraft();
            if (_lines.Count == 0) throw new ConstructionDomainException("The sheet has nobody on it.");
            Status = SalarySheetStatus.Posted;
            PostedBy = by;
            PostedAt = now;
            Touch(by);
        }

        public void Cancel(string reason, string? by)
        {
            RequireDraft();
            CancelReason = Text.Reason(reason, "cancel");
            Status = SalarySheetStatus.Cancelled;
            Touch(by);
        }

        public void MarkReversed(string reason, string? by)
        {
            if (Status != SalarySheetStatus.Posted) throw new ConstructionDomainException("Only a posted salary sheet can be reversed.");
            ReversalReason = Text.Reason(reason, "reverse the sheet");
            Status = SalarySheetStatus.Reversed;
            Touch(by);
        }

        private void Touch(string? by) { UpdatedBy = by; UpdatedAt = DateTime.UtcNow; }
    }

    public class SalarySheetLine : BaseEntity
    {
        public int SheetId { get; set; }
        public int LineNo { get; set; }
        /// <summary>The HRM employee, or empty for someone not in HRM (e.g. a night guard), known by name.</summary>
        public int? EmployeeId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Designation { get; set; }
        public decimal Gross { get; set; }
        public decimal AdvanceDeduction { get; set; }
        public decimal OtherDeduction { get; set; }
        public decimal Net { get; set; }
        public string? Remarks { get; set; }
    }

    /// <summary>
    /// Money given to a staff member ahead of salary. Posting: Dr staff advances / Cr cash or bank. It is recovered by the
    /// advance deduction on later salary sheets; what is still owed is per person (employee, or name when not in HRM).
    /// </summary>
    public class StaffAdvance : BaseEntity
    {
        private StaffAdvance() { }

        public string Number { get; private set; } = string.Empty;
        public int ProjectId { get; private set; }
        public int? EmployeeId { get; private set; }
        public string Name { get; private set; } = string.Empty;
        public DateTime AdvanceDate { get; private set; }
        public decimal Amount { get; private set; }
        public string PaymentAccountCode { get; private set; } = string.Empty;
        public string? Reason { get; private set; }
        public SalarySheetStatus Status { get; private set; } = SalarySheetStatus.Draft;
        public string? PostedBy { get; private set; }
        public DateTime? PostedAt { get; private set; }
        public string? CancelReason { get; private set; }
        public string? ReversalReason { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

        public static StaffAdvance Create(string number, int projectId, int? employeeId, string name, DateTime date, decimal amount, string paymentAccountCode,
            string? reason, DateTime today, string? by)
        {
            if (string.IsNullOrWhiteSpace(number)) throw new ConstructionDomainException("The number is required.");
            var a = new StaffAdvance { Number = number, CreatedBy = by };
            a.Update(projectId, employeeId, name, date, amount, paymentAccountCode, reason, today, by);
            return a;
        }

        public void Update(int projectId, int? employeeId, string name, DateTime date, decimal amount, string paymentAccountCode, string? reason, DateTime today, string? by)
        {
            if (Status != SalarySheetStatus.Draft) throw new ConstructionDomainException("Only a draft advance can be changed.");
            if (projectId <= 0) throw new ConstructionDomainException("Choose the project.");
            if (date.Date > today.Date) throw new ConstructionDomainException("The date cannot be in the future.");
            if (amount <= 0) throw new ConstructionDomainException("The amount must be greater than zero.");
            ProjectId = projectId;
            EmployeeId = employeeId is > 0 ? employeeId : null;
            Name = Text.Required(name, "The person's name", 150);
            AdvanceDate = date.Date;
            Amount = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
            PaymentAccountCode = Text.Required(paymentAccountCode, "The cash or bank account paid from", 50);
            Reason = Text.Optional(reason, "The reason", 300);
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }

        public void MarkPosted(string? by, DateTime now)
        {
            if (Status != SalarySheetStatus.Draft) throw new ConstructionDomainException("Only a draft advance can be posted.");
            Status = SalarySheetStatus.Posted;
            PostedBy = by;
            PostedAt = now;
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }

        public void Cancel(string reason, string? by)
        {
            if (Status != SalarySheetStatus.Draft) throw new ConstructionDomainException("Only a draft advance can be cancelled.");
            CancelReason = Text.Reason(reason, "cancel");
            Status = SalarySheetStatus.Cancelled;
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }

        public void MarkReversed(string reason, string? by)
        {
            if (Status != SalarySheetStatus.Posted) throw new ConstructionDomainException("Only a posted advance can be reversed.");
            ReversalReason = Text.Reason(reason, "reverse the advance");
            Status = SalarySheetStatus.Reversed;
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }
    }
}
