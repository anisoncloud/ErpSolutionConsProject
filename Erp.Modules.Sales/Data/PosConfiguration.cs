using Erp.Modules.Sales.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Sales.Data
{
    public class PosConfiguration :
        IEntityTypeConfiguration<PosTerminal>,
        IEntityTypeConfiguration<PosSession>,
        IEntityTypeConfiguration<PosSessionCount>,
        IEntityTypeConfiguration<PosSale>,
        IEntityTypeConfiguration<PosSaleLine>,
        IEntityTypeConfiguration<PosSalePayment>,
        IEntityTypeConfiguration<PosReturn>,
        IEntityTypeConfiguration<PosReturnLine>
    {
        private const string Schema = SalesConfiguration.Schema;

        public void Configure(EntityTypeBuilder<PosTerminal> b)
        {
            b.ToTable("PosTerminal", Schema);
            b.Property(x => x.Code).HasMaxLength(20).IsRequired();
            b.Property(x => x.Name).HasMaxLength(100).IsRequired();
            b.Property(x => x.ReceiptPrefix).HasMaxLength(10).IsRequired();
            b.Property(x => x.DeviceId).HasMaxLength(64);
            b.Property(x => x.DeviceLinkedBy).HasMaxLength(256);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasIndex(x => x.ReceiptPrefix).IsUnique().HasFilter("[IsDeleted] = 0");
            // One terminal per device.
            b.HasIndex(x => x.DeviceId).IsUnique().HasFilter("[DeviceId] IS NOT NULL AND [IsDeleted] = 0");
            // The warehouse is a soft link (Purchase & Inventory).
            b.HasIndex(x => x.WarehouseId);
        }

        public void Configure(EntityTypeBuilder<PosSession> b)
        {
            b.ToTable("PosSession", Schema, t => t.HasCheckConstraint("CK_PosSession_Float", "[OpeningFloat] >= 0"));
            b.Property(x => x.Number).HasMaxLength(30).IsRequired();
            b.Property(x => x.OpeningFloat).HasPrecision(18, 4);
            b.Property(x => x.ClosedBy).HasMaxLength(256);
            b.Property(x => x.CloseNotes).HasMaxLength(500);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.Ignore(x => x.Difference);
            b.HasIndex(x => x.Number).IsUnique();
            // One open session per terminal.
            b.HasIndex(x => x.PosTerminalId).IsUnique().HasFilter("[Status] = 1 AND [IsDeleted] = 0").HasDatabaseName("IX_PosSession_OpenPerTerminal");
            b.HasIndex(x => new { x.PosTerminalId, x.OpenedAt });
            b.HasOne<PosTerminal>().WithMany().HasForeignKey(x => x.PosTerminalId).OnDelete(DeleteBehavior.Restrict);
            b.HasMany(x => x.Counts).WithOne().HasForeignKey(c => c.PosSessionId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Counts).UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<PosSessionCount> b)
        {
            b.ToTable("PosSessionCount", Schema, t => t.HasCheckConstraint("CK_PosSessionCount_Counted", "[Counted] >= 0"));
            b.Property(x => x.Expected).HasPrecision(18, 4);
            b.Property(x => x.Counted).HasPrecision(18, 4);
            b.Property(x => x.Difference).HasPrecision(18, 4);
            b.HasIndex(x => new { x.PosSessionId, x.Method }).IsUnique();
        }

        public void Configure(EntityTypeBuilder<PosSale> b)
        {
            b.ToTable("PosSale", Schema, t =>
            {
                t.HasCheckConstraint("CK_PosSale_Total", "[Total] > 0 AND [Net] + [Vat] = [Total]");
                t.HasCheckConstraint("CK_PosSale_Change", "[Change] >= 0");
            });
            b.Property(x => x.Number).HasMaxLength(30).IsRequired();
            b.Property(x => x.ReceiptNumber).HasMaxLength(30).IsRequired();
            b.Property(x => x.StockDate).HasColumnType("date");
            b.Property(x => x.Net).HasPrecision(18, 4);
            b.Property(x => x.Vat).HasPrecision(18, 4);
            b.Property(x => x.Total).HasPrecision(18, 4);
            b.Property(x => x.Change).HasPrecision(18, 4);
            b.Property(x => x.ReviewNote).HasMaxLength(500);
            b.Property(x => x.CreditReturned).HasPrecision(18, 4);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.Ignore(x => x.CreditAmount);
            b.Ignore(x => x.CreditLeft);
            b.HasIndex(x => x.ClientSaleId).IsUnique();
            b.HasIndex(x => x.Number).IsUnique();
            b.HasIndex(x => new { x.PosTerminalId, x.ReceiptNumber }).IsUnique();
            b.HasIndex(x => x.PosSessionId);
            b.HasIndex(x => x.CustomerId);
            b.HasIndex(x => x.NeedsReview).HasFilter("[NeedsReview] = 1");
            b.HasOne<PosTerminal>().WithMany().HasForeignKey(x => x.PosTerminalId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<PosSession>().WithMany().HasForeignKey(x => x.PosSessionId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            b.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.PosSaleId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
            b.HasMany(x => x.Payments).WithOne().HasForeignKey(p => p.PosSaleId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Payments).UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<PosSaleLine> b)
        {
            b.ToTable("PosSaleLine", Schema, t => t.HasCheckConstraint("CK_PosSaleLine_Quantity", "[Quantity] > 0"));
            DocumentConfiguration.Line(b);
            b.Property(x => x.Cost).HasPrecision(18, 4);
            b.Property(x => x.PriceNote).HasMaxLength(300);
            b.Property(x => x.ReturnedQuantity).HasPrecision(18, 4);
        }

        public void Configure(EntityTypeBuilder<PosReturn> b)
        {
            b.ToTable("PosReturn", Schema, t => t.HasCheckConstraint("CK_PosReturn_Total", "[Total] >= 0 AND [Net] + [Vat] = [Total]"));
            b.Property(x => x.Number).HasMaxLength(30).IsRequired();
            b.Property(x => x.Reason).HasMaxLength(300).IsRequired();
            b.Property(x => x.StockDate).HasColumnType("date");
            b.Property(x => x.Net).HasPrecision(18, 4);
            b.Property(x => x.Vat).HasPrecision(18, 4);
            b.Property(x => x.Total).HasPrecision(18, 4);
            b.Ignore(x => x.TotalCost);
            b.HasIndex(x => x.ClientReturnId).IsUnique();
            b.HasIndex(x => x.Number).IsUnique();
            b.HasIndex(x => x.PosSessionId);
            b.HasIndex(x => x.PosSaleId);
            b.HasOne<PosTerminal>().WithMany().HasForeignKey(x => x.PosTerminalId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<PosSession>().WithMany().HasForeignKey(x => x.PosSessionId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<PosSale>().WithMany().HasForeignKey(x => x.PosSaleId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            b.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.PosReturnId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<PosReturnLine> b)
        {
            b.ToTable("PosReturnLine", Schema, t => t.HasCheckConstraint("CK_PosReturnLine_Quantity", "[Quantity] > 0"));
            b.Property(x => x.ProductCode).HasMaxLength(40).IsRequired();
            b.Property(x => x.ProductName).HasMaxLength(150).IsRequired();
            b.Property(x => x.UnitCode).HasMaxLength(20).IsRequired();
            b.Property(x => x.Quantity).HasPrecision(18, 4);
            b.Property(x => x.VatRatePercent).HasPrecision(5, 2);
            b.Property(x => x.Net).HasPrecision(18, 4);
            b.Property(x => x.Vat).HasPrecision(18, 4);
            b.Property(x => x.Total).HasPrecision(18, 4);
            b.Property(x => x.Cost).HasPrecision(18, 4);
            b.HasIndex(x => x.PosSaleLineId);
            b.HasOne<PosSaleLine>().WithMany().HasForeignKey(x => x.PosSaleLineId).OnDelete(DeleteBehavior.Restrict);
        }

        public void Configure(EntityTypeBuilder<PosSalePayment> b)
        {
            b.ToTable("PosSalePayment", Schema, t => t.HasCheckConstraint("CK_PosSalePayment_Amount", "[Amount] > 0"));
            b.Property(x => x.Amount).HasPrecision(18, 4);
            b.Property(x => x.Reference).HasMaxLength(60);
        }
    }
}
