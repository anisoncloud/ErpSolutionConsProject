using Erp.Modules.Sales.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Sales.Data
{
    public class SalesConfiguration :
        IEntityTypeConfiguration<SalesSettings>,
        IEntityTypeConfiguration<SalesSequence>
    {
        public const string Schema = "sales";

        public void Configure(EntityTypeBuilder<SalesSettings> b)
        {
            b.ToTable("Settings", Schema);
            b.Property(x => x.ProductIncomeAccount).HasMaxLength(30).IsRequired();
            b.Property(x => x.ServiceIncomeAccount).HasMaxLength(30).IsRequired();
            b.Property(x => x.CostOfSalesAccount).HasMaxLength(30).IsRequired();
            b.Property(x => x.SalesDiscountAccount).HasMaxLength(30).IsRequired();
            b.Property(x => x.CashOverShortAccount).HasMaxLength(30).IsRequired();
            b.Property(x => x.DiscountLimitPercent).HasPrecision(5, 2);
            b.Property(x => x.PosPriceTolerance).HasPrecision(18, 4).HasDefaultValue(0.01m);
            b.Property(x => x.PosCashAccount).HasMaxLength(30).IsRequired().HasDefaultValue("");
            b.Property(x => x.PosCardAccount).HasMaxLength(30).IsRequired().HasDefaultValue("");
            b.Property(x => x.PosWalletAccount).HasMaxLength(30).IsRequired().HasDefaultValue("");
            b.Property(x => x.ReceiptHeader).HasMaxLength(500);
            b.Property(x => x.ReceiptFooter).HasMaxLength(500);
        }

        public void Configure(EntityTypeBuilder<SalesSequence> b)
        {
            b.ToTable("Sequence", Schema);
            b.Property(x => x.Key).HasMaxLength(20).IsRequired();
            b.Property(x => x.RowVersion).IsRowVersion();
            b.HasIndex(x => new { x.Key, x.Year }).IsUnique();
        }
    }
}
