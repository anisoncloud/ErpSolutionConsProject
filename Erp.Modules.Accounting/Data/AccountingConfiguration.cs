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
