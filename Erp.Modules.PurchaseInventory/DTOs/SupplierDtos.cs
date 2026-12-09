using Erp.Modules.PurchaseInventory.Enums;

namespace Erp.Modules.PurchaseInventory.DTOs
{
    /// <summary>A directory supplier as the other services of this module see it.</summary>
    public record SupplierRef(int Id, string Code, string Name, string? ContactPerson, string? Phone, string? Email, int PaymentTermsDays,
        bool IsActive, int? AccountingPartyId)
    {
        public bool IsProspect => AccountingPartyId is null;
    }

    public class SupplierListItemDto
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? ContactPerson { get; set; }
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public bool IsActive { get; set; }
        public SupplierStage Stage { get; set; }
        public DateTime? BecameSupplierAt { get; set; }
    }

    public class SupplierContactDto
    {
        public string? Name { get; set; }
        public string? Designation { get; set; }
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public bool IsPrimary { get; set; }
    }

    public class SupplierEditDto
    {
        public int Id { get; set; }
        /// <summary>Blank on a new supplier: a code is given (SUP-00001).</summary>
        public string? Code { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Address { get; set; }
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public string? Website { get; set; }
        public string? Tin { get; set; }
        public string? Bin { get; set; }
        public int PaymentTermsDays { get; set; } = 30;
        public string? Notes { get; set; }
        public bool IsActive { get; set; } = true;
        public SupplierStage Stage { get; set; } = SupplierStage.Prospect;
        public List<SupplierContactDto> Contacts { get; set; } = new();
    }

    public record SupplierOrderRefDto(int Id, string Number, DateTime OrderDate, PurchaseOrderStatus Status, decimal Total);

    public class SupplierDetailsDto : SupplierEditDto
    {
        public int? AccountingPartyId { get; set; }
        public DateTime? BecameSupplierAt { get; set; }
        public string? CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
        public List<SupplierProductDto> Products { get; set; } = new();
        public List<SupplierOrderRefDto> Orders { get; set; } = new();
    }

    public record SupplierImportResult(int Imported, int Skipped, IReadOnlyList<string> Messages);
}
