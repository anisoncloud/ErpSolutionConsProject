using Erp.Modules.PurchaseInventory.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.PurchaseInventory.Data
{
    /// <summary>
    /// The supplier directory. Documents of this module (RFQ invitations, quotations, orders, invoices, product links) point to it
    /// with a real foreign key; Accounting's party is only a soft link (<see cref="Supplier.AccountingPartyId"/>).
    /// </summary>
    public class SupplierConfiguration :
        IEntityTypeConfiguration<Supplier>,
        IEntityTypeConfiguration<SupplierContact>
    {
        private const string Schema = PurchaseInventoryConfiguration.Schema;

        public void Configure(EntityTypeBuilder<Supplier> b)
        {
            b.ToTable("Supplier", Schema, t => t.HasCheckConstraint("CK_Supplier_Terms", "[PaymentTermsDays] >= 0 AND [PaymentTermsDays] <= 365"));
            b.Property(x => x.Code).HasMaxLength(20).IsRequired();
            b.Property(x => x.Name).HasMaxLength(150).IsRequired();
            b.Property(x => x.Address).HasMaxLength(300);
            b.Property(x => x.Phone).HasMaxLength(30);
            b.Property(x => x.Email).HasMaxLength(100);
            b.Property(x => x.Website).HasMaxLength(150);
            b.Property(x => x.Tin).HasMaxLength(30);
            b.Property(x => x.Bin).HasMaxLength(30);
            b.Property(x => x.Notes).HasMaxLength(1000);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.Ignore(x => x.IsProspect);
            b.Ignore(x => x.PrimaryContact);
            b.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasIndex(x => x.Name);
            b.HasIndex(x => x.AccountingPartyId).IsUnique().HasFilter("[AccountingPartyId] IS NOT NULL AND [IsDeleted] = 0");

            b.HasMany(x => x.Contacts).WithOne().HasForeignKey(c => c.SupplierId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Contacts).UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<SupplierContact> b)
        {
            b.ToTable("SupplierContact", Schema);
            b.Property(x => x.Name).HasMaxLength(100).IsRequired();
            b.Property(x => x.Designation).HasMaxLength(100);
            b.Property(x => x.Phone).HasMaxLength(30);
            b.Property(x => x.Email).HasMaxLength(100);
        }
    }
}
