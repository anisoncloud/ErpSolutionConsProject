using Erp.Modules.Sales.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Sales.Data
{
    /// <summary>Quotations and sales orders. The product is a soft link (Purchase &amp; Inventory); the customer a real foreign key.</summary>
    public class DocumentConfiguration :
        IEntityTypeConfiguration<Quotation>,
        IEntityTypeConfiguration<QuotationLine>,
        IEntityTypeConfiguration<SalesOrder>,
        IEntityTypeConfiguration<SalesOrderLine>,
        IEntityTypeConfiguration<Delivery>,
        IEntityTypeConfiguration<DeliveryLine>,
        IEntityTypeConfiguration<SalesInvoice>,
        IEntityTypeConfiguration<SalesInvoiceLine>,
        IEntityTypeConfiguration<SalesInvoiceVat>,
        IEntityTypeConfiguration<CustomerReceipt>,
        IEntityTypeConfiguration<ReceiptAllocation>,
        IEntityTypeConfiguration<SalesReturn>,
        IEntityTypeConfiguration<SalesReturnLine>,
        IEntityTypeConfiguration<CreditNote>,
        IEntityTypeConfiguration<CreditNoteLine>,
        IEntityTypeConfiguration<CreditNoteVat>,
        IEntityTypeConfiguration<CreditAllocation>
    {
        private const string Schema = SalesConfiguration.Schema;

        private static void Header<T>(EntityTypeBuilder<T> b) where T : SalesDocument
        {
            b.Property(x => x.Number).HasMaxLength(30).IsRequired();
            b.Property(x => x.DocumentDate).HasColumnType("date");
            b.Property(x => x.Notes).HasMaxLength(1000);
            b.Property(x => x.Net).HasPrecision(18, 4);
            b.Property(x => x.CalculatedVat).HasPrecision(18, 4);
            b.Property(x => x.Vat).HasPrecision(18, 4);
            b.Property(x => x.Total).HasPrecision(18, 4);
            b.Property(x => x.VatOverrideRate).HasPrecision(5, 2);
            b.Property(x => x.VatOverrideAmount).HasPrecision(18, 4);
            b.Property(x => x.VatOverrideReason).HasMaxLength(300);
            b.Property(x => x.VatOverrideBy).HasMaxLength(256);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.Ignore(x => x.CurrentOverride);
            b.HasIndex(x => x.Number).IsUnique();
            b.HasIndex(x => x.CustomerId);
            b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        }

        internal static void Line<T>(EntityTypeBuilder<T> b) where T : SalesLine
        {
            b.Property(x => x.ProductCode).HasMaxLength(40).IsRequired();
            b.Property(x => x.ProductName).HasMaxLength(150).IsRequired();
            b.Property(x => x.UnitCode).HasMaxLength(20).IsRequired();
            b.Property(x => x.Quantity).HasPrecision(18, 4);
            b.Property(x => x.UnitPrice).HasPrecision(18, 4);
            b.Property(x => x.Discount).HasPrecision(18, 4);
            b.Property(x => x.VatRatePercent).HasPrecision(5, 2);
            b.Property(x => x.Net).HasPrecision(18, 4);
            b.Property(x => x.Vat).HasPrecision(18, 4);
            b.Property(x => x.Total).HasPrecision(18, 4);
            b.HasIndex(x => x.ProductId);
        }

        public void Configure(EntityTypeBuilder<Quotation> b)
        {
            b.ToTable("Quotation", Schema);
            Header(b);
            b.Property(x => x.ValidUntil).HasColumnType("date");
            b.Property(x => x.RejectReason).HasMaxLength(300);
            b.Property(x => x.CancelReason).HasMaxLength(300);
            b.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.QuotationId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<QuotationLine> b)
        {
            b.ToTable("QuotationLine", Schema);
            Line(b);
        }

        public void Configure(EntityTypeBuilder<SalesOrder> b)
        {
            b.ToTable("SalesOrder", Schema, t => t.HasCheckConstraint("CK_SalesOrder_Terms", "[PaymentTermsDays] >= 0 AND [PaymentTermsDays] <= 365"));
            Header(b);
            b.Property(x => x.ExpectedDate).HasColumnType("date");
            b.Property(x => x.DeliveryAddress).HasMaxLength(300);
            b.Property(x => x.CustomerReference).HasMaxLength(60);
            b.Property(x => x.RejectionReason).HasMaxLength(300);
            b.Property(x => x.CancelReason).HasMaxLength(300);
            b.Property(x => x.CloseReason).HasMaxLength(300);
            b.Ignore(x => x.IsOpen);
            b.HasOne<Quotation>().WithMany().HasForeignKey(x => x.QuotationId).OnDelete(DeleteBehavior.Restrict);
            b.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.SalesOrderId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<SalesOrderLine> b)
        {
            b.ToTable("SalesOrderLine", Schema, t =>
            {
                t.HasCheckConstraint("CK_SalesOrderLine_Delivered", "[DeliveredQuantity] >= 0 AND [DeliveredQuantity] <= [Quantity]");
                t.HasCheckConstraint("CK_SalesOrderLine_Invoiced", "[InvoicedQuantity] >= 0 AND [InvoicedQuantity] <= [Quantity]");
            });
            Line(b);
            b.Property(x => x.DeliveredQuantity).HasPrecision(18, 4);
            b.Property(x => x.InvoicedQuantity).HasPrecision(18, 4);
            b.Property(x => x.RowVersion).IsRowVersion();
        }

        public void Configure(EntityTypeBuilder<SalesInvoice> b)
        {
            b.ToTable("SalesInvoice", Schema, t => t.HasCheckConstraint("CK_SalesInvoice_Paid", "[PaidAmount] >= 0 AND [PaidAmount] <= [Total]"));
            Header(b);
            b.Property(x => x.DueDate).HasColumnType("date");
            b.Property(x => x.PostedBy).HasMaxLength(256);
            b.Property(x => x.CancelReason).HasMaxLength(300);
            b.Property(x => x.PaidAmount).HasPrecision(18, 4);
            b.Ignore(x => x.Unpaid);
            b.HasIndex(x => x.SalesOrderId);
            b.HasOne<SalesOrder>().WithMany().HasForeignKey(x => x.SalesOrderId).OnDelete(DeleteBehavior.Restrict);
            b.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.SalesInvoiceId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
            b.HasMany(x => x.VatLines).WithOne().HasForeignKey(l => l.SalesInvoiceId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.VatLines).UsePropertyAccessMode(PropertyAccessMode.Field).HasField("_vat");
        }

        public void Configure(EntityTypeBuilder<CustomerReceipt> b)
        {
            b.ToTable("CustomerReceipt", Schema, t => t.HasCheckConstraint("CK_CustomerReceipt_Amount", "[Amount] > 0"));
            b.Property(x => x.Number).HasMaxLength(30).IsRequired();
            b.Property(x => x.ReceiptDate).HasColumnType("date");
            b.Property(x => x.Reference).HasMaxLength(60);
            b.Property(x => x.CashAccountCode).HasMaxLength(30).IsRequired();
            b.Property(x => x.CashAccountName).HasMaxLength(150).IsRequired();
            b.Property(x => x.Amount).HasPrecision(18, 4);
            b.Property(x => x.Notes).HasMaxLength(1000);
            b.Property(x => x.PostedBy).HasMaxLength(256);
            b.Property(x => x.CancelReason).HasMaxLength(300);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.Ignore(x => x.Allocated);
            b.Ignore(x => x.Unallocated);
            b.HasIndex(x => x.Number).IsUnique();
            b.HasIndex(x => x.CustomerId);
            b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            b.HasMany(x => x.Allocations).WithOne().HasForeignKey(a => a.CustomerReceiptId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Allocations).UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<ReceiptAllocation> b)
        {
            b.ToTable("ReceiptAllocation", Schema, t => t.HasCheckConstraint("CK_ReceiptAllocation_Amount", "[Amount] > 0"));
            b.Property(x => x.Amount).HasPrecision(18, 4);
            b.Property(x => x.AppliedOn).HasColumnType("date");
            b.HasIndex(x => x.SalesInvoiceId);
            b.HasOne<SalesInvoice>().WithMany().HasForeignKey(x => x.SalesInvoiceId).OnDelete(DeleteBehavior.Restrict);
        }

        private static void Credit<T>(EntityTypeBuilder<T> b) where T : CreditDocument
        {
            b.Property(x => x.Number).HasMaxLength(30).IsRequired();
            b.Property(x => x.Reason).HasMaxLength(500).IsRequired();
            b.Property(x => x.ApprovedBy).HasMaxLength(256);
            b.Property(x => x.RejectionReason).HasMaxLength(300);
            b.Property(x => x.CancelReason).HasMaxLength(300);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.HasIndex(x => x.Number).IsUnique();
            b.HasIndex(x => x.SalesInvoiceId);
            b.HasIndex(x => x.CustomerId);
            b.HasOne<SalesInvoice>().WithMany().HasForeignKey(x => x.SalesInvoiceId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        }

        public void Configure(EntityTypeBuilder<SalesReturn> b)
        {
            b.ToTable("SalesReturn", Schema);
            Credit(b);
            b.Property(x => x.ReturnDate).HasColumnType("date");
            b.Property(x => x.StockDate).HasColumnType("date");
            b.Ignore(x => x.TotalCost);
            // The warehouse is a soft link (Purchase & Inventory).
            b.HasIndex(x => x.WarehouseId);
            b.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.SalesReturnId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<SalesReturnLine> b)
        {
            b.ToTable("SalesReturnLine", Schema, t =>
            {
                t.HasCheckConstraint("CK_SalesReturnLine_Quantity", "[Quantity] > 0");
                t.HasCheckConstraint("CK_SalesReturnLine_Cost", "[Cost] >= 0");
            });
            b.Property(x => x.ProductCode).HasMaxLength(40).IsRequired();
            b.Property(x => x.ProductName).HasMaxLength(150).IsRequired();
            b.Property(x => x.UnitCode).HasMaxLength(20).IsRequired();
            b.Property(x => x.Quantity).HasPrecision(18, 4);
            b.Property(x => x.Cost).HasPrecision(18, 4);
            b.HasIndex(x => x.SalesInvoiceLineId);
            b.HasOne<SalesInvoiceLine>().WithMany().HasForeignKey(x => x.SalesInvoiceLineId).OnDelete(DeleteBehavior.Restrict);
        }

        public void Configure(EntityTypeBuilder<CreditNote> b)
        {
            b.ToTable("CreditNote", Schema);
            Credit(b);
            b.Property(x => x.NoteDate).HasColumnType("date");
            b.Property(x => x.Net).HasPrecision(18, 4);
            b.Property(x => x.Vat).HasPrecision(18, 4);
            b.Property(x => x.Total).HasPrecision(18, 4);
            b.Ignore(x => x.Unallocated);
            b.HasIndex(x => x.SalesReturnId);
            b.HasOne<SalesReturn>().WithMany().HasForeignKey(x => x.SalesReturnId).OnDelete(DeleteBehavior.Restrict);
            b.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.CreditNoteId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
            b.HasMany(x => x.VatLines).WithOne().HasForeignKey(l => l.CreditNoteId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.VatLines).UsePropertyAccessMode(PropertyAccessMode.Field).HasField("_vat");
            b.HasMany(x => x.Allocations).WithOne().HasForeignKey(a => a.CreditNoteId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Allocations).UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<CreditNoteLine> b)
        {
            b.ToTable("CreditNoteLine", Schema, t => t.HasCheckConstraint("CK_CreditNoteLine_Quantity", "[Quantity] > 0"));
            Line(b);
            b.HasIndex(x => x.SalesInvoiceLineId);
            b.HasOne<SalesInvoiceLine>().WithMany().HasForeignKey(x => x.SalesInvoiceLineId).OnDelete(DeleteBehavior.Restrict);
        }

        public void Configure(EntityTypeBuilder<CreditNoteVat> b)
        {
            b.ToTable("CreditNoteVat", Schema, t => t.HasCheckConstraint("CK_CreditNoteVat_Amount", "[Amount] >= 0"));
            b.Property(x => x.RatePercent).HasPrecision(9, 4);
            b.Property(x => x.Base).HasPrecision(18, 4);
            b.Property(x => x.Amount).HasPrecision(18, 4);
            b.HasIndex(x => new { x.CreditNoteId, x.VatCodeId }).IsUnique();
        }

        public void Configure(EntityTypeBuilder<CreditAllocation> b)
        {
            b.ToTable("CreditAllocation", Schema, t => t.HasCheckConstraint("CK_CreditAllocation_Amount", "[Amount] > 0"));
            b.Property(x => x.Amount).HasPrecision(18, 4);
            b.Property(x => x.AppliedOn).HasColumnType("date");
            b.HasIndex(x => x.SalesInvoiceId);
            b.HasOne<SalesInvoice>().WithMany().HasForeignKey(x => x.SalesInvoiceId).OnDelete(DeleteBehavior.Restrict);
        }

        public void Configure(EntityTypeBuilder<SalesInvoiceLine> b)
        {
            b.ToTable("SalesInvoiceLine", Schema, t =>
            {
                t.HasCheckConstraint("CK_SalesInvoiceLine_Quantity", "[Quantity] > 0");
                t.HasCheckConstraint("CK_SalesInvoiceLine_Credited", "[CreditedQuantity] >= 0 AND [CreditedQuantity] <= [Quantity]");
            });
            Line(b);
            b.Property(x => x.CreditedQuantity).HasPrecision(18, 4);
            b.HasIndex(x => x.SalesOrderLineId);
            b.HasOne<SalesOrderLine>().WithMany().HasForeignKey(x => x.SalesOrderLineId).OnDelete(DeleteBehavior.Restrict);
        }

        public void Configure(EntityTypeBuilder<SalesInvoiceVat> b)
        {
            b.ToTable("SalesInvoiceVat", Schema, t => t.HasCheckConstraint("CK_SalesInvoiceVat_Amount", "[Amount] >= 0"));
            b.Property(x => x.RatePercent).HasPrecision(9, 4);
            b.Property(x => x.Base).HasPrecision(18, 4);
            b.Property(x => x.Amount).HasPrecision(18, 4);
            b.HasIndex(x => new { x.SalesInvoiceId, x.VatCodeId }).IsUnique();
        }

        public void Configure(EntityTypeBuilder<Delivery> b)
        {
            b.ToTable("Delivery", Schema);
            b.Property(x => x.Number).HasMaxLength(30).IsRequired();
            b.Property(x => x.DeliveryDate).HasColumnType("date");
            b.Property(x => x.StockDate).HasColumnType("date");
            b.Property(x => x.ReverseStockDate).HasColumnType("date");
            b.Property(x => x.Notes).HasMaxLength(1000);
            b.Property(x => x.PostedBy).HasMaxLength(256);
            b.Property(x => x.ReversedBy).HasMaxLength(256);
            b.Property(x => x.CancelReason).HasMaxLength(300);
            b.Property(x => x.ReverseReason).HasMaxLength(300);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.Ignore(x => x.TotalCost);
            b.HasIndex(x => x.Number).IsUnique();
            b.HasIndex(x => x.SalesOrderId);
            // The warehouse is a soft link (Purchase & Inventory).
            b.HasIndex(x => x.WarehouseId);
            b.HasOne<SalesOrder>().WithMany().HasForeignKey(x => x.SalesOrderId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            b.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.DeliveryId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<DeliveryLine> b)
        {
            b.ToTable("DeliveryLine", Schema, t =>
            {
                t.HasCheckConstraint("CK_DeliveryLine_Quantity", "[Quantity] > 0");
                t.HasCheckConstraint("CK_DeliveryLine_Cost", "[Cost] >= 0");
            });
            b.Property(x => x.ProductCode).HasMaxLength(40).IsRequired();
            b.Property(x => x.ProductName).HasMaxLength(150).IsRequired();
            b.Property(x => x.UnitCode).HasMaxLength(20).IsRequired();
            b.Property(x => x.Quantity).HasPrecision(18, 4);
            b.Property(x => x.Cost).HasPrecision(18, 2);
            b.HasIndex(x => x.SalesOrderLineId);
            b.HasOne<SalesOrderLine>().WithMany().HasForeignKey(x => x.SalesOrderLineId).OnDelete(DeleteBehavior.Restrict);
        }
    }
}
