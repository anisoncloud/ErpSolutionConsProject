using Erp.Modules.PurchaseInventory.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.PurchaseInventory.Data
{
    public class InventoryConfiguration :
        IEntityTypeConfiguration<Warehouse>,
        IEntityTypeConfiguration<GoodsReceipt>,
        IEntityTypeConfiguration<GoodsReceiptLine>,
        IEntityTypeConfiguration<StockBalance>,
        IEntityTypeConfiguration<StockMovement>,
        IEntityTypeConfiguration<StockIssue>,
        IEntityTypeConfiguration<StockIssueLine>,
        IEntityTypeConfiguration<StockAdjustment>,
        IEntityTypeConfiguration<StockAdjustmentLine>
    {
        private const string Schema = PurchaseInventoryConfiguration.Schema;

        public void Configure(EntityTypeBuilder<Warehouse> b)
        {
            b.ToTable("Warehouse", Schema);
            b.Property(x => x.Code).HasMaxLength(20).IsRequired();
            b.Property(x => x.Name).HasMaxLength(100).IsRequired();
            b.Property(x => x.Address).HasMaxLength(300);
            b.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
        }

        public void Configure(EntityTypeBuilder<GoodsReceipt> b)
        {
            b.ToTable("GoodsReceipt", Schema);
            b.Property(x => x.Number).HasMaxLength(30).IsRequired();
            b.Property(x => x.DeliveryNote).HasMaxLength(50);
            b.Property(x => x.Notes).HasMaxLength(500);
            b.Property(x => x.InspectedBy).HasMaxLength(256);
            b.Property(x => x.PostedBy).HasMaxLength(256);
            b.Property(x => x.CancelReason).HasMaxLength(300);
            b.Property(x => x.ReversalReason).HasMaxLength(300);
            b.Property(x => x.Status).HasConversion<int>();
            b.Property(x => x.RowVersion).IsRowVersion();
            b.Ignore(x => x.IsPending);
            b.HasIndex(x => x.Number).IsUnique();
            b.HasIndex(x => x.Status);
            b.HasOne<PurchaseOrder>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            b.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.ReceiptId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<GoodsReceiptLine> b)
        {
            b.ToTable("GoodsReceiptLine", Schema);
            b.Property(x => x.DeliveredQuantity).HasPrecision(18, 4);
            b.Property(x => x.AcceptedQuantity).HasPrecision(18, 4);
            b.Property(x => x.UnitCost).HasPrecision(18, 4);
            b.Property(x => x.RejectionReason).HasMaxLength(300);
            b.Ignore(x => x.RejectedQuantity);
            b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            // No foreign key to the order line: order lines are only changed while the order is a draft, before any receipt.
            b.HasIndex(x => x.OrderLineId);
        }

        public void Configure(EntityTypeBuilder<StockBalance> b)
        {
            b.ToTable("StockBalance", Schema);
            b.Property(x => x.Quantity).HasPrecision(18, 4);
            b.Property(x => x.Value).HasPrecision(18, 2);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.Ignore(x => x.AverageCost);
            b.HasIndex(x => new { x.ProductId, x.WarehouseId }).IsUnique();
            b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        }

        public void Configure(EntityTypeBuilder<StockMovement> b)
        {
            b.ToTable("StockMovement", Schema);
            b.Property(x => x.Type).HasConversion<int>();
            b.Property(x => x.Quantity).HasPrecision(18, 4);
            b.Property(x => x.UnitCost).HasPrecision(18, 4);
            b.Property(x => x.Value).HasPrecision(18, 2);
            b.Property(x => x.BalanceQuantity).HasPrecision(18, 4);
            b.Property(x => x.BalanceValue).HasPrecision(18, 2);
            b.Property(x => x.ReferenceNumber).HasMaxLength(30).IsRequired();
            b.HasIndex(x => new { x.ProductId, x.WarehouseId, x.Id });
            b.HasIndex(x => x.Date);
            b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        }

        public void Configure(EntityTypeBuilder<StockIssue> b)
        {
            b.ToTable("StockIssue", Schema);
            b.Property(x => x.Number).HasMaxLength(30).IsRequired();
            b.Property(x => x.IssuedTo).HasMaxLength(100).IsRequired();
            b.Property(x => x.Purpose).HasMaxLength(500);
            b.Property(x => x.PostedBy).HasMaxLength(256);
            b.Property(x => x.CancelReason).HasMaxLength(300);
            b.Property(x => x.ReversalReason).HasMaxLength(300);
            b.Property(x => x.Status).HasConversion<int>();
            b.Property(x => x.RowVersion).IsRowVersion();
            b.HasIndex(x => x.Number).IsUnique();
            b.HasIndex(x => x.Status);
            b.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            b.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.IssueId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<StockIssueLine> b)
        {
            b.ToTable("StockIssueLine", Schema);
            b.Property(x => x.Quantity).HasPrecision(18, 4);
            b.Property(x => x.UnitCost).HasPrecision(18, 4);
            b.Property(x => x.Value).HasPrecision(18, 2);
            b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        }

        public void Configure(EntityTypeBuilder<StockAdjustment> b)
        {
            b.ToTable("StockAdjustment", Schema);
            b.Property(x => x.Number).HasMaxLength(30).IsRequired();
            b.Property(x => x.Reason).HasMaxLength(300).IsRequired();
            b.Property(x => x.ApprovedBy).HasMaxLength(256);
            b.Property(x => x.RejectionReason).HasMaxLength(300);
            b.Property(x => x.CancelReason).HasMaxLength(300);
            b.Property(x => x.Status).HasConversion<int>();
            b.Property(x => x.RowVersion).IsRowVersion();
            b.HasIndex(x => x.Number).IsUnique();
            b.HasIndex(x => x.Status);
            b.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            b.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.AdjustmentId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<StockAdjustmentLine> b)
        {
            b.ToTable("StockAdjustmentLine", Schema);
            b.Property(x => x.Quantity).HasPrecision(18, 4);
            b.Property(x => x.UnitCost).HasPrecision(18, 4);
            b.Property(x => x.Value).HasPrecision(18, 2);
            b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        }
    }
}
