using Erp.Modules.PurchaseInventory.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.PurchaseInventory.Data
{
    /// <summary>Direct purchases. <see cref="DirectPurchase.ProjectId"/> is a soft link to Construction (no foreign key).</summary>
    public class DirectPurchaseConfiguration :
        IEntityTypeConfiguration<DirectPurchase>,
        IEntityTypeConfiguration<DirectPurchaseLine>
    {
        private const string Schema = PurchaseInventoryConfiguration.Schema;

        public void Configure(EntityTypeBuilder<DirectPurchase> b)
        {
            b.ToTable("DirectPurchase", Schema);
            b.Property(x => x.Number).HasMaxLength(30).IsRequired();
            b.Property(x => x.VendorName).HasMaxLength(150);
            b.Property(x => x.BillNo).HasMaxLength(50);
            b.Property(x => x.CashAccountCode).HasMaxLength(50);
            b.Property(x => x.Notes).HasMaxLength(500);
            b.Property(x => x.PostedBy).HasMaxLength(256);
            b.Property(x => x.CancelReason).HasMaxLength(300);
            b.Property(x => x.ReversalReason).HasMaxLength(300);
            b.Property(x => x.Status).HasConversion<int>();
            b.Property(x => x.Payment).HasConversion<int>();
            b.Property(x => x.RowVersion).IsRowVersion();
            b.Ignore(x => x.Total);
            b.HasIndex(x => x.Number).IsUnique();
            b.HasIndex(x => x.Status);
            b.HasIndex(x => x.ProjectId);
            b.HasIndex(x => x.PurchaseDate);
            b.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            b.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.PurchaseId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<DirectPurchaseLine> b)
        {
            b.ToTable("DirectPurchaseLine", Schema, t => t.HasCheckConstraint("CK_DirectPurchaseLine_Quantity", "[Quantity] > 0 AND [UnitPrice] >= 0"));
            b.Property(x => x.Quantity).HasPrecision(18, 4);
            b.Property(x => x.UnitPrice).HasPrecision(18, 4);
            b.Property(x => x.Amount).HasPrecision(18, 2);
            b.Property(x => x.TruckCount).HasPrecision(9, 2);
            b.Property(x => x.VehicleNo).HasMaxLength(30);
            b.Property(x => x.ChallanNo).HasMaxLength(50);
            b.HasIndex(x => x.ProductId);
            b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        }
    }
}
