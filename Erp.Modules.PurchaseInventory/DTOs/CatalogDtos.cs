using Erp.Modules.PurchaseInventory.Enums;

namespace Erp.Modules.PurchaseInventory.DTOs
{
    public class UnitOfMeasureDto
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
    }

    public class CategoryDto
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public int? ParentId { get; set; }
        public string? ParentName { get; set; }
        /// <summary>0 for a root category. Only set on lists.</summary>
        public int Depth { get; set; }
        public int ProductCount { get; set; }
        public bool IsActive { get; set; } = true;
    }

    public class ProductDto
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public int CategoryId { get; set; }
        public string? CategoryName { get; set; }
        public int UnitOfMeasureId { get; set; }
        public string? UnitCode { get; set; }
        public bool IsStocked { get; set; } = true;
        public decimal ReorderLevel { get; set; }
        public decimal PurchasePrice { get; set; }
        public decimal SalePrice { get; set; }
        public bool IsService { get; set; }
        public bool PriceIncludesVat { get; set; }
        public int? SalesVatCodeId { get; set; }
        public string? Barcode { get; set; }
        public bool IsActive { get; set; } = true;
        public int SupplierCount { get; set; }
    }

    public class ProductPriceDto
    {
        public PriceKind Kind { get; set; }
        public decimal Amount { get; set; }
        public DateTime EffectiveFrom { get; set; }
        public string? Note { get; set; }
        public string? ChangedBy { get; set; }
    }

    public class SupplierProductDto
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public int SupplierId { get; set; }
        public string? ProductCode { get; set; }
        public string? ProductName { get; set; }
        public string? SupplierCode { get; set; }
        public string? SupplierName { get; set; }
        public string? SupplierSku { get; set; }
        public decimal LastPrice { get; set; }
        public DateTime? LastPriceDate { get; set; }
        public int LeadTimeDays { get; set; }
        public decimal MinOrderQuantity { get; set; }
        public bool IsPreferred { get; set; }
    }

    /// <summary>A directory supplier to choose. A prospect becomes a supplier (and an Accounting party) on its first approved order.</summary>
    public record SupplierOptionDto(int Id, string Code, string Name, bool IsProspect = false)
    {
        public string Label => IsProspect ? $"{Name} (prospect)" : Name;
    }
}
