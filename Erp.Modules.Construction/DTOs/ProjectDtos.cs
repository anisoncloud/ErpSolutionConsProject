using Erp.Modules.Construction.Enums;

namespace Erp.Modules.Construction.DTOs
{
    public class ProjectListItemDto
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Address { get; set; }
        public string? ClientName { get; set; }
        public DateTime? StartDate { get; set; }
        public DateTime? ExpectedEndDate { get; set; }
        public decimal Budget { get; set; }
        public ProjectStatus Status { get; set; }
        public bool IsActive { get; set; }
        public int? WarehouseId { get; set; }
    }

    /// <summary>The project form. <see cref="Code"/> is read only once the project exists.</summary>
    public class ProjectFormDto
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Address { get; set; }
        public string? ClientName { get; set; }
        public DateTime? StartDate { get; set; }
        public DateTime? ExpectedEndDate { get; set; }
        public decimal Budget { get; set; }
        public ProjectStatus Status { get; set; } = ProjectStatus.Planning;
        public bool IsActive { get; set; } = true;
        public string? Notes { get; set; }
        /// <summary>Read only: set when the project is created.</summary>
        public int? WarehouseId { get; set; }
    }
}
