using Erp.Core;
using Erp.Modules.Construction.Enums;

namespace Erp.Modules.Construction.Entities
{
    /// <summary>
    /// A building project (site). Every purchase, issue, expense, contractor bill and salary sheet is tagged with one.
    /// <see cref="Code"/> is the cost center written on voucher lines, so it cannot change once the project is created.
    /// <see cref="WarehouseId"/> is its site store in Purchase &amp; Inventory (soft link, no foreign key across modules).
    /// </summary>
    public class Project : BaseEntity
    {
        public const int CodeMax = 15;
        /// <summary>The site store's warehouse code: this prefix + the project code (warehouse codes are up to 20 characters).</summary>
        public const string StorePrefix = "SITE-";

        private Project() { }

        public string Code { get; private set; } = string.Empty;
        public string Name { get; private set; } = string.Empty;
        public string? Address { get; private set; }
        public string? ClientName { get; private set; }
        public DateTime? StartDate { get; private set; }
        public DateTime? ExpectedEndDate { get; private set; }
        public decimal Budget { get; private set; }
        public ProjectStatus Status { get; private set; } = ProjectStatus.Planning;
        public int? WarehouseId { get; private set; }
        public string? Notes { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

        /// <summary>Open for new transactions: active and not completed.</summary>
        public bool IsOpen => IsActive && Status != ProjectStatus.Completed;

        public static Project Create(string code, string name, string? address, string? clientName, DateTime? startDate,
            DateTime? expectedEndDate, decimal budget, string? notes, string? by)
        {
            var project = new Project { Code = CleanCode(code), CreatedBy = by };
            project.Update(name, address, clientName, startDate, expectedEndDate, budget, notes, by);
            return project;
        }

        public void Update(string name, string? address, string? clientName, DateTime? startDate, DateTime? expectedEndDate,
            decimal budget, string? notes, string? by)
        {
            Name = Required(name, "The project name", 150);
            Address = Optional(address, "The address", 300);
            ClientName = Optional(clientName, "The client or owner", 150);
            if (budget < 0) throw new ConstructionDomainException("The budget cannot be negative.");
            if (startDate is { } s && expectedEndDate is { } e && e.Date < s.Date)
                throw new ConstructionDomainException("The expected end date cannot be before the start date.");
            StartDate = startDate?.Date;
            ExpectedEndDate = expectedEndDate?.Date;
            Budget = budget;
            Notes = Optional(notes, "The notes", 1000);
            Touch(by);
        }

        public void LinkStore(int warehouseId, string? by)
        {
            if (warehouseId <= 0) throw new ConstructionDomainException("The site store was not created.");
            WarehouseId = warehouseId;
            Touch(by);
        }

        public void SetStatus(ProjectStatus status, string? by)
        {
            if (!Enum.IsDefined(status)) throw new ConstructionDomainException("Choose a valid status.");
            Status = status;
            Touch(by);
        }

        public void SetActive(bool active, string? by)
        {
            IsActive = active;
            Touch(by);
        }

        public static string CleanCode(string? code)
        {
            var c = (code ?? "").Trim().ToUpperInvariant();
            if (c.Length == 0) throw new ConstructionDomainException("The project code is required.");
            if (c.Length > CodeMax) throw new ConstructionDomainException($"The project code can be up to {CodeMax} characters.");
            if (!c.All(ch => char.IsLetterOrDigit(ch) || ch == '-' || ch == '_'))
                throw new ConstructionDomainException("The project code may contain only letters, digits, '-' and '_'.");
            return c;
        }

        private static string Required(string? text, string what, int max)
            => Optional(text, what, max) ?? throw new ConstructionDomainException($"{what} is required.");

        private static string? Optional(string? text, string what, int max)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var t = text.Trim();
            if (t.Length > max) throw new ConstructionDomainException($"{what} can be up to {max} characters.");
            return t;
        }

        private void Touch(string? by) { UpdatedBy = by; UpdatedAt = DateTime.UtcNow; }
    }
}
