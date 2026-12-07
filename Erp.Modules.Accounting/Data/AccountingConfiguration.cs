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
            b.Property(x => x.ClosedBy).HasMaxLength(256);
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
            b.Property(x => x.SourceModule).HasMaxLength(50);
            b.Property(x => x.SourceKey).HasMaxLength(100);
            b.HasIndex(x => new { x.CompanyId, x.SourceModule, x.SourceKey }).IsUnique()
                .HasFilter("[SourceModule] IS NOT NULL AND [IsDeleted] = 0");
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
            b.HasIndex(x => x.PartyId);
            b.Property(x => x.TaxBase).HasColumnType("decimal(18,4)");
            b.Property(x => x.TaxRate).HasColumnType("decimal(9,4)");
            b.HasIndex(x => new { x.IsTaxLine, x.TaxCodeId });
        }
    }

    public class TaxCodeConfiguration : IEntityTypeConfiguration<TaxCode>
    {
        public void Configure(EntityTypeBuilder<TaxCode> b)
        {
            b.ToTable("TaxCode", "acc", t => t.HasCheckConstraint("CK_TaxCode_Rate", "[RatePercent] >= 0 AND [RatePercent] <= 100"));
            b.Property(x => x.Code).HasMaxLength(20).IsRequired();
            b.Property(x => x.Name).HasMaxLength(100).IsRequired();
            b.Property(x => x.RatePercent).HasColumnType("decimal(9,4)");
            b.Property(x => x.Notes).HasMaxLength(300);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.HasOne(x => x.LedgerAccount).WithMany().HasForeignKey(x => x.LedgerAccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique().HasFilter("[IsDeleted] = 0");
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
            b.HasIndex(x => x.IsClosing);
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

namespace Erp.Modules.Accounting.Data
{
    public class PartyConfiguration : IEntityTypeConfiguration<Party>
    {
        public void Configure(EntityTypeBuilder<Party> b)
        {
            b.ToTable("Party", "acc", t => t.HasCheckConstraint("CK_Party_Terms", "[PaymentTermsDays] >= 0 AND [CreditLimit] >= 0"));
            b.Property(x => x.Code).IsRequired().HasMaxLength(20);
            b.Property(x => x.Name).IsRequired().HasMaxLength(150);
            b.Property(x => x.ContactPerson).HasMaxLength(100);
            b.Property(x => x.Phone).HasMaxLength(30);
            b.Property(x => x.Email).HasMaxLength(100);
            b.Property(x => x.Address).HasMaxLength(300);
            b.Property(x => x.Tin).HasMaxLength(30);
            b.Property(x => x.Bin).HasMaxLength(30);
            b.Property(x => x.CreditLimit).HasColumnType("decimal(18,4)");
            b.Property(x => x.RowVersion).IsRowVersion();
            b.HasOne(x => x.ControlAccount).WithMany().HasForeignKey(x => x.ControlAccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => new { x.CompanyId, x.Kind, x.Code }).IsUnique().HasFilter("[IsDeleted] = 0");
            // One party per CRM company and kind. No foreign key: CRM is optional.
            b.HasIndex(x => new { x.CompanyId, x.Kind, x.CrmCompanyId }).IsUnique().HasFilter("[IsDeleted] = 0 AND [CrmCompanyId] IS NOT NULL");
            // One party per directory supplier. No foreign key: Purchase & Inventory is optional.
            b.HasIndex(x => new { x.CompanyId, x.Kind, x.PurchaseSupplierId }).IsUnique().HasFilter("[IsDeleted] = 0 AND [PurchaseSupplierId] IS NOT NULL");
            // One party per sales directory customer. No foreign key: Sales is optional.
            b.HasIndex(x => new { x.CompanyId, x.Kind, x.SalesCustomerId }).IsUnique().HasFilter("[IsDeleted] = 0 AND [SalesCustomerId] IS NOT NULL");
        }
    }

    public class OpenItemConfiguration : IEntityTypeConfiguration<OpenItem>
    {
        public void Configure(EntityTypeBuilder<OpenItem> b)
        {
            b.ToTable("OpenItem", "acc", t => t.HasCheckConstraint("CK_OpenItem_Amounts",
                "[OriginalAmount] > 0 AND [AllocatedAmount] >= 0 AND [AllocatedAmount] <= [OriginalAmount]"));
            b.Property(x => x.VoucherNo).IsRequired().HasMaxLength(30);
            b.Property(x => x.Narration).HasMaxLength(500);
            b.Property(x => x.OriginalAmount).HasColumnType("decimal(18,4)");
            b.Property(x => x.AllocatedAmount).HasColumnType("decimal(18,4)");
            b.Property(x => x.RowVersion).IsRowVersion();
            b.HasOne(x => x.Party).WithMany().HasForeignKey(x => x.PartyId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => new { x.PartyId, x.IsCharge });
            b.HasIndex(x => x.VoucherId);
        }
    }

    public class AllocationConfiguration : IEntityTypeConfiguration<Allocation>
    {
        public void Configure(EntityTypeBuilder<Allocation> b)
        {
            b.ToTable("Allocation", "acc", t => t.HasCheckConstraint("CK_Allocation_Amount", "[Amount] > 0"));
            b.Property(x => x.Amount).HasColumnType("decimal(18,4)");
            b.HasOne(x => x.ChargeItem).WithMany().HasForeignKey(x => x.ChargeItemId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne(x => x.CreditItem).WithMany().HasForeignKey(x => x.CreditItemId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => x.VoucherId);
            b.HasIndex(x => x.ChargeItemId);
            b.HasIndex(x => x.CreditItemId);
            b.Property(x => x.SourceModule).HasMaxLength(50);
            b.Property(x => x.SourceKey).HasMaxLength(100);
            b.HasIndex(x => new { x.CompanyId, x.SourceModule, x.SourceKey }).IsUnique()
                .HasFilter("[SourceModule] IS NOT NULL AND [IsDeleted] = 0");
        }
    }

    public class BankAccountConfiguration : IEntityTypeConfiguration<BankAccount>
    {
        public void Configure(EntityTypeBuilder<BankAccount> b)
        {
            b.ToTable("BankAccount", "acc");
            b.Property(x => x.BankName).HasMaxLength(100).IsRequired();
            b.Property(x => x.Branch).HasMaxLength(100);
            b.Property(x => x.AccountNumber).HasMaxLength(40).IsRequired();
            b.Property(x => x.CurrencyCode).HasMaxLength(3).IsRequired();
            b.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => new { x.CompanyId, x.AccountId }).IsUnique().HasFilter("[IsDeleted] = 0");
        }
    }

    public class BankStatementConfiguration : IEntityTypeConfiguration<BankStatement>
    {
        public void Configure(EntityTypeBuilder<BankStatement> b)
        {
            b.ToTable("BankStatement", "acc");
            b.Property(x => x.FileName).HasMaxLength(260);
            b.Property(x => x.OpeningBalance).HasColumnType("decimal(18,4)");
            b.Property(x => x.ClosingBalance).HasColumnType("decimal(18,4)");
            b.HasOne(x => x.BankAccount).WithMany().HasForeignKey(x => x.BankAccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasMany(x => x.Lines).WithOne(l => l.Statement).HasForeignKey(l => l.StatementId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => new { x.BankAccountId, x.FromDate, x.ToDate });
        }
    }

    public class BankStatementLineConfiguration : IEntityTypeConfiguration<BankStatementLine>
    {
        public void Configure(EntityTypeBuilder<BankStatementLine> b)
        {
            b.ToTable("BankStatementLine", "acc", t => t.HasCheckConstraint("CK_BankStatementLine_Amount", "[Amount] <> 0"));
            b.Property(x => x.Description).HasMaxLength(300);
            b.Property(x => x.Reference).HasMaxLength(60);
            b.Property(x => x.Amount).HasColumnType("decimal(18,4)");
            b.HasIndex(x => new { x.BankAccountId, x.Date });
            b.HasIndex(x => x.StatementId);
        }
    }

    public class BankMatchConfiguration : IEntityTypeConfiguration<BankMatch>
    {
        public void Configure(EntityTypeBuilder<BankMatch> b)
        {
            b.ToTable("BankMatch", "acc", t => t.HasCheckConstraint("CK_BankMatch_OneSide",
                "([StatementLineId] IS NOT NULL AND [LedgerEntryId] IS NULL) OR ([StatementLineId] IS NULL AND [LedgerEntryId] IS NOT NULL)"));
            b.HasIndex(x => x.GroupId);
            // a line or an entry can sit in only one live match
            b.HasIndex(x => x.StatementLineId).IsUnique().HasFilter("[StatementLineId] IS NOT NULL AND [IsDeleted] = 0");
            b.HasIndex(x => x.LedgerEntryId).IsUnique().HasFilter("[LedgerEntryId] IS NOT NULL AND [IsDeleted] = 0");
            b.HasIndex(x => x.BankAccountId);
        }
    }

    public class ChequeConfiguration : IEntityTypeConfiguration<Cheque>
    {
        public void Configure(EntityTypeBuilder<Cheque> b)
        {
            b.ToTable("Cheque", "acc", t => t.HasCheckConstraint("CK_Cheque_Amount", "[Amount] > 0"));
            b.Property(x => x.ChequeNo).HasMaxLength(30).IsRequired();
            b.Property(x => x.Party).HasMaxLength(150);
            b.Property(x => x.Notes).HasMaxLength(300);
            b.Property(x => x.Amount).HasColumnType("decimal(18,4)");
            b.HasOne(x => x.BankAccount).WithMany().HasForeignKey(x => x.BankAccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => new { x.BankAccountId, x.ChequeNo, x.Direction });
            b.HasIndex(x => x.Status);
        }
    }

    public class BankReconciliationConfiguration : IEntityTypeConfiguration<BankReconciliation>
    {
        public void Configure(EntityTypeBuilder<BankReconciliation> b)
        {
            b.ToTable("BankReconciliation", "acc");
            foreach (var p in new[] { nameof(BankReconciliation.StatementBalance), nameof(BankReconciliation.GlBalance), nameof(BankReconciliation.DepositsInTransit),
                nameof(BankReconciliation.OutstandingPayments), nameof(BankReconciliation.UnrecordedDeposits), nameof(BankReconciliation.UnrecordedWithdrawals) })
                b.Property(p).HasColumnType("decimal(18,4)");
            b.Property(x => x.CompletedBy).HasMaxLength(256);
            b.HasIndex(x => x.StatementId).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasIndex(x => new { x.BankAccountId, x.AsOfDate });
        }
    }
}
