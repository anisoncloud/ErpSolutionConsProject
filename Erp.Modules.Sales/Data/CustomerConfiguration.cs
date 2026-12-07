using Erp.Modules.Sales.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Sales.Data
{
    /// <summary>
    /// The customer directory. Sales documents will point to it with a real foreign key; the CRM company and the Accounting party are
    /// soft links only.
    /// </summary>
    public class CustomerConfiguration :
        IEntityTypeConfiguration<Customer>,
        IEntityTypeConfiguration<CustomerContact>,
        IEntityTypeConfiguration<CustomerPrice>
    {
        private const string Schema = SalesConfiguration.Schema;

        public void Configure(EntityTypeBuilder<Customer> b)
        {
            b.ToTable("Customer", Schema, t =>
            {
                t.HasCheckConstraint("CK_Customer_Terms", "[PaymentTermsDays] >= 0 AND [PaymentTermsDays] <= 365");
                t.HasCheckConstraint("CK_Customer_CreditLimit", "[CreditLimit] >= 0");
            });
            b.Property(x => x.Code).HasMaxLength(20).IsRequired();
            b.Property(x => x.Name).HasMaxLength(150).IsRequired();
            b.Property(x => x.Address).HasMaxLength(300);
            b.Property(x => x.Phone).HasMaxLength(30);
            b.Property(x => x.PhoneKey).HasMaxLength(30);
            b.Property(x => x.Email).HasMaxLength(100);
            b.Property(x => x.Tin).HasMaxLength(30);
            b.Property(x => x.Bin).HasMaxLength(30);
            b.Property(x => x.Notes).HasMaxLength(1000);
            b.Property(x => x.CreditLimit).HasPrecision(18, 4);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.Ignore(x => x.IsProspect);
            b.Ignore(x => x.PrimaryContact);
            b.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasIndex(x => x.Name);
            b.HasIndex(x => x.PhoneKey);
            b.HasIndex(x => x.ClientId).IsUnique();
            b.HasIndex(x => x.CrmCompanyId).IsUnique().HasFilter("[CrmCompanyId] IS NOT NULL AND [IsDeleted] = 0");
            b.HasIndex(x => x.AccountingPartyId).IsUnique().HasFilter("[AccountingPartyId] IS NOT NULL AND [IsDeleted] = 0");
            // Only one walk-in customer.
            b.HasIndex(x => x.IsWalkIn).IsUnique().HasFilter("[IsWalkIn] = 1 AND [IsDeleted] = 0");

            b.HasMany(x => x.Contacts).WithOne().HasForeignKey(c => c.CustomerId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Contacts).UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<CustomerContact> b)
        {
            b.ToTable("CustomerContact", Schema);
            b.Property(x => x.Name).HasMaxLength(100).IsRequired();
            b.Property(x => x.Designation).HasMaxLength(100);
            b.Property(x => x.Phone).HasMaxLength(30);
            b.Property(x => x.Email).HasMaxLength(100);
        }

        public void Configure(EntityTypeBuilder<CustomerPrice> b)
        {
            b.ToTable("CustomerPrice", Schema, t =>
            {
                t.HasCheckConstraint("CK_CustomerPrice_Price", "[Price] >= 0");
                t.HasCheckConstraint("CK_CustomerPrice_Dates", "[ValidTo] IS NULL OR [ValidTo] >= [ValidFrom]");
            });
            b.Property(x => x.Price).HasPrecision(18, 4);
            b.Property(x => x.ValidFrom).HasColumnType("date");
            b.Property(x => x.ValidTo).HasColumnType("date");
            b.Property(x => x.Note).HasMaxLength(200);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => new { x.CustomerId, x.ProductId, x.ValidFrom }).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasIndex(x => x.ProductId);
        }
    }
}
