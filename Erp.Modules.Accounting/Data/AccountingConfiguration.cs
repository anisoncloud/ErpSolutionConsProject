using Erp.Modules.Accounting.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Accounting.Data
{
    public class AccountConfiguration : IEntityTypeConfiguration<Account>
    {
        public void Configure(EntityTypeBuilder<Account> b)
        {
            b.ToTable("Account", "acc", t => t.HasCheckConstraint("CK_Account_GroupNotPostable", "[IsGroup] = 0 OR [IsPostingAllowed] = 0"));
            b.Property(x => x.Code).IsRequired().HasMaxLength(30);
            b.Property(x => x.Name).IsRequired().HasMaxLength(200);
            b.Property(x => x.NameBn).HasMaxLength(200);
            b.Property(x => x.CurrencyCode).IsRequired().HasMaxLength(3);
            b.Property(x => x.OpeningBalance).HasColumnType("decimal(18,4)");
            b.Property(x => x.RowVersion).IsRowVersion();
            b.HasOne(x => x.Parent).WithMany(x => x.Children).HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasIndex(x => x.ParentId);
        }
    }

    public class FiscalYearConfiguration : IEntityTypeConfiguration<FiscalYear>
    {
        public void Configure(EntityTypeBuilder<FiscalYear> b)
        {
            b.ToTable("FiscalYear", "acc");
            b.Property(x => x.Name).IsRequired().HasMaxLength(50);
            b.HasIndex(x => new { x.CompanyId, x.StartDate });
            b.HasMany(x => x.Periods).WithOne(x => x.FiscalYear).HasForeignKey(x => x.FiscalYearId).OnDelete(DeleteBehavior.Restrict);
        }
    }

    public class FiscalPeriodConfiguration : IEntityTypeConfiguration<FiscalPeriod>
    {
        public void Configure(EntityTypeBuilder<FiscalPeriod> b)
        {
            b.ToTable("FiscalPeriod", "acc");
            b.Property(x => x.Name).IsRequired().HasMaxLength(50);
            b.Property(x => x.StatusChangedBy).HasMaxLength(256);
            b.Property(x => x.StatusReason).HasMaxLength(500);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.HasIndex(x => new { x.CompanyId, x.StartDate, x.EndDate });
        }
    }

    public class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
    {
        public void Configure(EntityTypeBuilder<AuditLog> b)
        {
            b.ToTable("AuditLog", "acc");
            b.Property(x => x.UserName).HasMaxLength(256);
            b.Property(x => x.IpAddress).HasMaxLength(64);
            b.Property(x => x.Action).IsRequired().HasMaxLength(50);
            b.Property(x => x.EntityName).IsRequired().HasMaxLength(100);
            b.Property(x => x.EntityId).IsRequired().HasMaxLength(64);
            b.Property(x => x.Reason).HasMaxLength(500);
            b.Property(x => x.CorrelationId).HasMaxLength(64);
            b.HasIndex(x => new { x.EntityName, x.EntityId });
            b.HasIndex(x => x.At);
        }
    }
}

namespace Erp.Modules.Accounting.Data
{
    public class VoucherConfiguration : IEntityTypeConfiguration<Voucher>
    {
        public void Configure(EntityTypeBuilder<Voucher> b)
        {
            b.ToTable("Voucher", "acc", t => t.HasCheckConstraint("CK_Voucher_ExchangeRate", "[ExchangeRate] > 0"));
            b.Property(x => x.VoucherNo).HasMaxLength(30);
            b.Property(x => x.Reference).HasMaxLength(100);
            b.Property(x => x.Narration).HasMaxLength(500);
            b.Property(x => x.CurrencyCode).IsRequired().HasMaxLength(3);
            b.Property(x => x.ExchangeRate).HasColumnType("decimal(18,6)");
            b.Property(x => x.RowVersion).IsRowVersion();
            b.Property(x => x.SubmittedBy).HasMaxLength(256);
            b.Property(x => x.ApprovedBy).HasMaxLength(256);
            b.Property(x => x.PostedBy).HasMaxLength(256);
            b.Property(x => x.RejectionReason).HasMaxLength(500);
            b.HasMany(x => x.Lines).WithOne(x => x.Voucher).HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(x => new { x.CompanyId, x.VoucherType, x.VoucherNo }).IsUnique()
                .HasFilter("[VoucherNo] IS NOT NULL AND [IsDeleted] = 0");
            b.HasIndex(x => new { x.CompanyId, x.VoucherDate });
            b.HasIndex(x => x.Status);
        }
    }

    public class VoucherLineConfiguration : IEntityTypeConfiguration<VoucherLine>
    {
        public void Configure(EntityTypeBuilder<VoucherLine> b)
        {
            // DB-level safeguard for the one-sided, positive-amount rule.
            b.ToTable("VoucherLine", "acc", t => t.HasCheckConstraint("CK_VoucherLine_OneSided",
                "([Debit] > 0 AND [Credit] = 0) OR ([Credit] > 0 AND [Debit] = 0)"));
            b.Property(x => x.Debit).HasColumnType("decimal(18,4)");
            b.Property(x => x.Credit).HasColumnType("decimal(18,4)");
            b.Property(x => x.Narration).HasMaxLength(300);
            b.Property(x => x.CostCenter).HasMaxLength(50);
            b.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => x.VoucherId);
            b.HasIndex(x => x.AccountId);
        }
    }
}

namespace Erp.Modules.Accounting.Data
{
    public class VoucherSequenceConfiguration : IEntityTypeConfiguration<VoucherSequence>
    {
        public void Configure(EntityTypeBuilder<VoucherSequence> b)
        {
            b.ToTable("VoucherSequence", "acc");
            b.Property(x => x.RowVersion).IsRowVersion();
            b.HasIndex(x => new { x.CompanyId, x.VoucherType, x.FiscalYearId }).IsUnique();
        }
    }

    public class LedgerEntryConfiguration : IEntityTypeConfiguration<LedgerEntry>
    {
        public void Configure(EntityTypeBuilder<LedgerEntry> b)
        {
            b.ToTable("LedgerEntry", "acc", t => t.HasCheckConstraint("CK_LedgerEntry_OneSided",
                "([Debit] > 0 AND [Credit] = 0) OR ([Credit] > 0 AND [Debit] = 0)"));
            b.Property(x => x.VoucherNo).IsRequired().HasMaxLength(30);
            b.Property(x => x.Debit).HasColumnType("decimal(18,4)");
            b.Property(x => x.Credit).HasColumnType("decimal(18,4)");
            b.Property(x => x.Narration).HasMaxLength(500);
            b.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => new { x.AccountId, x.PostingDate });
            b.HasIndex(x => x.VoucherId);
            b.HasIndex(x => x.FiscalPeriodId);
        }
    }

    public class ApprovalRecordConfiguration : IEntityTypeConfiguration<ApprovalRecord>
    {
        public void Configure(EntityTypeBuilder<ApprovalRecord> b)
        {
            b.ToTable("ApprovalRecord", "acc");
            b.Property(x => x.Action).IsRequired().HasMaxLength(30);
            b.Property(x => x.ActedBy).HasMaxLength(256);
            b.Property(x => x.Comment).HasMaxLength(500);
            b.HasIndex(x => x.VoucherId);
        }
    }
}
