using Erp.Modules.PurchaseInventory.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.PurchaseInventory.Data
{
    public class PurchaseInventoryConfiguration :
        IEntityTypeConfiguration<UnitOfMeasure>,
        IEntityTypeConfiguration<ProductCategory>,
        IEntityTypeConfiguration<Product>,
        IEntityTypeConfiguration<ProductPrice>,
        IEntityTypeConfiguration<SupplierProduct>
    {
        public const string Schema = "pi";

        public void Configure(EntityTypeBuilder<UnitOfMeasure> b)
        {
            b.ToTable("UnitOfMeasure", Schema);
            b.Property(x => x.Code).HasMaxLength(20).IsRequired();
            b.Property(x => x.Name).HasMaxLength(60).IsRequired();
            b.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
        }

        public void Configure(EntityTypeBuilder<ProductCategory> b)
        {
            b.ToTable("ProductCategory", Schema);
            b.Property(x => x.Code).HasMaxLength(30).IsRequired();
            b.Property(x => x.Name).HasMaxLength(100).IsRequired();
            b.HasOne(x => x.Parent).WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
        }

        public void Configure(EntityTypeBuilder<Product> b)
        {
            b.ToTable("Product", Schema);
            b.Property(x => x.Code).HasMaxLength(40).IsRequired();
            b.Property(x => x.Name).HasMaxLength(150).IsRequired();
            b.Property(x => x.Description).HasMaxLength(500);
            b.Property(x => x.Barcode).HasMaxLength(50);
            b.Property(x => x.ReorderLevel).HasPrecision(18, 4);
            b.Property(x => x.PurchasePrice).HasPrecision(18, 4);
            b.Property(x => x.SalePrice).HasPrecision(18, 4);
            b.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne(x => x.UnitOfMeasure).WithMany().HasForeignKey(x => x.UnitOfMeasureId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasIndex(x => x.Barcode).IsUnique().HasFilter("[IsDeleted] = 0 AND [Barcode] IS NOT NULL");
        }

        public void Configure(EntityTypeBuilder<ProductPrice> b)
        {
            b.ToTable("ProductPrice", Schema);
            b.Property(x => x.Amount).HasPrecision(18, 4);
            b.Property(x => x.Note).HasMaxLength(200);
            b.HasOne(x => x.Product).WithMany(p => p.Prices).HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(x => new { x.ProductId, x.Kind, x.EffectiveFrom });
        }

        public void Configure(EntityTypeBuilder<SupplierProduct> b)
        {
            b.ToTable("SupplierProduct", Schema);
            b.Property(x => x.SupplierSku).HasMaxLength(60);
            b.Property(x => x.LastPrice).HasPrecision(18, 4);
            b.Property(x => x.MinOrderQuantity).HasPrecision(18, 4);
            b.HasOne(x => x.Product).WithMany(p => p.Suppliers).HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(x => new { x.ProductId, x.SupplierId }).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasIndex(x => x.SupplierId);
            b.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
        }
    }
}
