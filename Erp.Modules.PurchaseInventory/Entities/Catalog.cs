using Erp.Core;
using Erp.Modules.PurchaseInventory.Enums;

namespace Erp.Modules.PurchaseInventory.Entities
{
    public class UnitOfMeasure : BaseEntity
    {
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
    }

    /// <summary>A node of the product category tree.</summary>
    public class ProductCategory : BaseEntity
    {
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public int? ParentId { get; set; }
        public ProductCategory? Parent { get; set; }
    }

    public class Product : BaseEntity
    {
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public int CategoryId { get; set; }
        public ProductCategory? Category { get; set; }
        public int UnitOfMeasureId { get; set; }
        public UnitOfMeasure? UnitOfMeasure { get; set; }
        /// <summary>False for services and other things that never enter stock.</summary>
        public bool IsStocked { get; set; } = true;
        public decimal ReorderLevel { get; set; }
        /// <summary>Current default prices. Every change is also written to <see cref="ProductPrice"/> as history.</summary>
        public decimal PurchasePrice { get; set; }
        public decimal SalePrice { get; set; }
        /// <summary>A service (never stocked). Sales sells a service only at a price agreed with the customer, never at <see cref="SalePrice"/>.</summary>
        public bool IsService { get; set; }
        /// <summary>Whether <see cref="SalePrice"/> includes VAT (usual for shop prices) or is before VAT.</summary>
        public bool PriceIncludesVat { get; set; }
        /// <summary>Accounting's output VAT code for selling this product. Null: Sales uses its default VAT code.</summary>
        public int? SalesVatCodeId { get; set; }
        public string? Barcode { get; set; }
        public ICollection<ProductPrice> Prices { get; set; } = new List<ProductPrice>();
        public ICollection<SupplierProduct> Suppliers { get; set; } = new List<SupplierProduct>();
    }

    /// <summary>One price the product had, from <see cref="EffectiveFrom"/>. Append-only.</summary>
    public class ProductPrice : BaseEntity
    {
        public int ProductId { get; set; }
        public Product? Product { get; set; }
        public PriceKind Kind { get; set; }
        public decimal Amount { get; set; }
        public DateTime EffectiveFrom { get; set; }
        public string? Note { get; set; }
    }

    /// <summary>A supplier that can supply a product. The supplier is an Accounting party (soft link: no foreign key across modules).</summary>
    public class SupplierProduct : BaseEntity
    {
        public int ProductId { get; set; }
        public Product? Product { get; set; }
        public int SupplierId { get; set; }
        public string? SupplierSku { get; set; }
        public decimal LastPrice { get; set; }
        public DateTime? LastPriceDate { get; set; }
        public int LeadTimeDays { get; set; }
        public decimal MinOrderQuantity { get; set; }
        public bool IsPreferred { get; set; }
    }
}
