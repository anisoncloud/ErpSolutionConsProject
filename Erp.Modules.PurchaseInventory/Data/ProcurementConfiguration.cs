using Erp.Modules.PurchaseInventory.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.PurchaseInventory.Data
{
    public class ProcurementConfiguration :
        IEntityTypeConfiguration<Rfq>,
        IEntityTypeConfiguration<RfqLine>,
        IEntityTypeConfiguration<RfqSupplier>,
        IEntityTypeConfiguration<SupplierQuotation>,
        IEntityTypeConfiguration<QuotationLine>,
        IEntityTypeConfiguration<NegotiationNote>,
        IEntityTypeConfiguration<PiSequence>
    {
        private const string Schema = PurchaseInventoryConfiguration.Schema;

        public void Configure(EntityTypeBuilder<Rfq> b)
        {
            b.ToTable("Rfq", Schema);
            b.Property(x => x.Number).HasMaxLength(30).IsRequired();
            b.Property(x => x.Title).HasMaxLength(150).IsRequired();
            b.Property(x => x.Description).HasMaxLength(1000);
            b.Property(x => x.AwardReason).HasMaxLength(500);
            b.Property(x => x.AwardedBy).HasMaxLength(256);
            b.Property(x => x.CancelReason).HasMaxLength(300);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.Property(x => x.Status).HasConversion<int>();
            b.HasIndex(x => x.Number).IsUnique();
            b.HasIndex(x => x.Status);

            b.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.RfqId).OnDelete(DeleteBehavior.Cascade);
            b.HasMany(x => x.Suppliers).WithOne().HasForeignKey(s => s.RfqId).OnDelete(DeleteBehavior.Cascade);
            b.HasMany(x => x.Quotations).WithOne().HasForeignKey(q => q.RfqId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
            b.Navigation(x => x.Suppliers).UsePropertyAccessMode(PropertyAccessMode.Field);
            b.Navigation(x => x.Quotations).UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<RfqLine> b)
        {
            b.ToTable("RfqLine", Schema);
            b.Property(x => x.Quantity).HasPrecision(18, 4);
            b.Property(x => x.Specification).HasMaxLength(300);
            b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => new { x.RfqId, x.ProductId });
        }

        public void Configure(EntityTypeBuilder<RfqSupplier> b)
        {
            b.ToTable("RfqSupplier", Schema);
            b.HasIndex(x => new { x.RfqId, x.SupplierId }).IsUnique();
            b.HasIndex(x => x.SupplierId);
            b.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
        }

        public void Configure(EntityTypeBuilder<SupplierQuotation> b)
        {
            b.ToTable("SupplierQuotation", Schema);
            b.Property(x => x.Reference).HasMaxLength(60);
            b.Property(x => x.Notes).HasMaxLength(1000);
            b.Property(x => x.Status).HasConversion<int>();
            b.Ignore(x => x.Total);
            b.HasIndex(x => new { x.RfqId, x.SupplierId }).IsUnique();
            b.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            b.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.QuotationId).OnDelete(DeleteBehavior.Cascade);
            b.HasMany(x => x.NegotiationNotes).WithOne().HasForeignKey(n => n.QuotationId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
            b.Navigation(x => x.NegotiationNotes).HasField("_notes").UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<QuotationLine> b)
        {
            b.ToTable("QuotationLine", Schema);
            b.Property(x => x.UnitPrice).HasPrecision(18, 4);
            b.Property(x => x.Quantity).HasPrecision(18, 4);
            b.Property(x => x.Remarks).HasMaxLength(300);
            b.Ignore(x => x.Total);
            // No cascade from the RFQ line: a quoted line must keep its RFQ line (lines are locked once the RFQ is sent).
            b.HasOne<RfqLine>().WithMany().HasForeignKey(x => x.RfqLineId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => new { x.QuotationId, x.RfqLineId }).IsUnique();
        }

        public void Configure(EntityTypeBuilder<NegotiationNote> b)
        {
            b.ToTable("NegotiationNote", Schema);
            b.Property(x => x.Text).HasMaxLength(1000).IsRequired();
        }

        public void Configure(EntityTypeBuilder<PiSequence> b)
        {
            b.ToTable("Sequence", Schema);
            b.Property(x => x.Key).HasMaxLength(20).IsRequired();
            b.Property(x => x.RowVersion).IsRowVersion();
            b.HasIndex(x => new { x.Key, x.Year }).IsUnique();
        }
    }
}
