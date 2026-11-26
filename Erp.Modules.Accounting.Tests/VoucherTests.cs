using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Xunit;

namespace Erp.Modules.Accounting.Tests
{
    public class VoucherTests
    {
        private static readonly DateTime Date = new(2026, 7, 15);

        private static VoucherLineInput Dr(decimal amount, int account = 10) => new(account, amount, 0);
        private static VoucherLineInput Cr(decimal amount, int account = 20) => new(account, 0, amount);

        private static Voucher NewVoucher(params VoucherLineInput[] lines) =>
            Voucher.Create(null, VoucherType.Journal, Date, "REF-1", "Test", "BDT", 1m,
                lines.Length > 0 ? lines : new[] { Dr(100), Cr(100) }, "alice");

        [Fact]
        public void Balanced_voucher_is_created_as_draft_with_numbered_lines()
        {
            var v = NewVoucher(Dr(100), Dr(50), Cr(150));

            Assert.Equal(VoucherStatus.Draft, v.Status);
            Assert.Null(v.VoucherNo);
            Assert.Equal(3, v.Lines.Count);
            Assert.Equal(new[] { 1, 2, 3 }, v.Lines.Select(l => l.LineNo));
            Assert.Equal(150m, v.TotalDebit);
            Assert.Equal(150m, v.TotalCredit);
            Assert.Equal(0m, v.Difference);
            v.EnsureBalanced();
        }

        [Fact]
        public void Unbalanced_voucher_is_rejected()
        {
            var ex = Assert.Throws<AccountingDomainException>(() => NewVoucher(Dr(100), Cr(99.9999m)));
            Assert.Contains("not balanced", ex.Message);
        }

        [Fact]
        public void At_least_two_lines_are_required()
        {
            Assert.Throws<AccountingDomainException>(() => NewVoucher(Dr(100)));
            Assert.Throws<AccountingDomainException>(() =>
                Voucher.Create(null, VoucherType.Journal, Date, null, null, "BDT", 1m, Array.Empty<VoucherLineInput>(), "a"));
        }

        [Fact]
        public void Line_cannot_have_both_sides()
        {
            Assert.Throws<AccountingDomainException>(() =>
                NewVoucher(new VoucherLineInput(10, 50, 50), Cr(0.01m)));
        }

        [Fact]
        public void Line_cannot_be_zero_or_negative()
        {
            Assert.Throws<AccountingDomainException>(() => NewVoucher(new VoucherLineInput(10, 0, 0), Cr(100)));
            Assert.Throws<AccountingDomainException>(() => NewVoucher(new VoucherLineInput(10, -100, 0), Cr(-100)));
        }

        [Fact]
        public void Line_needs_an_account()
        {
            Assert.Throws<AccountingDomainException>(() => NewVoucher(Dr(100, account: 0), Cr(100)));
        }

        [Fact]
        public void More_than_four_decimals_are_rejected_not_rounded()
        {
            Assert.Throws<AccountingDomainException>(() => NewVoucher(Dr(100.00001m), Cr(100.00001m)));
            NewVoucher(Dr(100.0001m), Cr(100.0001m)); // exactly 4 decimals is fine
        }

        [Fact]
        public void Header_is_validated()
        {
            Assert.Throws<AccountingDomainException>(() =>
                Voucher.Create(null, VoucherType.Journal, default, null, null, "BDT", 1m, new[] { Dr(1), Cr(1) }, "a"));
            Assert.Throws<AccountingDomainException>(() =>
                Voucher.Create(null, VoucherType.Journal, Date, null, null, "BD", 1m, new[] { Dr(1), Cr(1) }, "a"));
            Assert.Throws<AccountingDomainException>(() =>
                Voucher.Create(null, VoucherType.Journal, Date, null, null, "BDT", 0m, new[] { Dr(1), Cr(1) }, "a"));
            Assert.Throws<AccountingDomainException>(() =>
                Voucher.Create(null, VoucherType.Journal, Date, new string('r', 101), null, "BDT", 1m, new[] { Dr(1), Cr(1) }, "a"));
        }

        [Fact]
        public void Header_values_are_trimmed_and_date_loses_time()
        {
            var v = Voucher.Create(null, VoucherType.Journal, new DateTime(2026, 7, 15, 14, 30, 0), "  R1 ", " note ", "bdt", 1m,
                new[] { Dr(1), Cr(1) }, "a");
            Assert.Equal(new DateTime(2026, 7, 15), v.VoucherDate);
            Assert.Equal("R1", v.Reference);
            Assert.Equal("note", v.Narration);
            Assert.Equal("BDT", v.CurrencyCode);
        }

        [Fact]
        public void UpdateDraft_replaces_lines_and_renumbers()
        {
            var v = NewVoucher();
            v.UpdateDraft(Date.AddDays(1), "R2", "changed", "BDT", 1m, new[] { Dr(70), Dr(30), Cr(100) }, "bob");

            Assert.Equal(3, v.Lines.Count);
            Assert.Equal(new[] { 1, 2, 3 }, v.Lines.Select(l => l.LineNo));
            Assert.Equal("R2", v.Reference);
            Assert.Equal("bob", v.UpdatedBy);
        }

        [Fact]
        public void Failed_update_leaves_existing_lines_untouched()
        {
            var v = NewVoucher(Dr(100), Cr(100));
            Assert.Throws<AccountingDomainException>(() =>
                v.UpdateDraft(Date, null, null, "BDT", 1m, new[] { Dr(100), Cr(1) }, "bob"));

            Assert.Equal(2, v.Lines.Count);
            Assert.Equal(100m, v.TotalDebit);
            Assert.Equal(100m, v.TotalCredit);
        }

        [Theory]
        [InlineData(VoucherStatus.PendingApproval)]
        [InlineData(VoucherStatus.Approved)]
        [InlineData(VoucherStatus.Posted)]
        [InlineData(VoucherStatus.Reversed)]
        public void Non_draft_vouchers_are_immutable(VoucherStatus status)
        {
            var v = NewVoucher();
            ForceStatus(v, status);
            Assert.False(v.IsEditable);
            Assert.Throws<AccountingDomainException>(() =>
                v.UpdateDraft(Date, null, null, "BDT", 1m, new[] { Dr(1), Cr(1) }, "bob"));
        }

        [Fact]
        public void Rejected_voucher_can_be_corrected_and_returns_to_draft()
        {
            var v = NewVoucher();
            ForceStatus(v, VoucherStatus.Rejected);
            Assert.True(v.IsEditable);
            v.UpdateDraft(Date, null, null, "BDT", 1m, new[] { Dr(5), Cr(5) }, "bob");
            Assert.Equal(VoucherStatus.Draft, v.Status);
        }

        [Fact]
        public void Only_drafts_can_be_deleted()
        {
            var v = NewVoucher();
            v.EnsureCanDelete();
            ForceStatus(v, VoucherStatus.Rejected);
            Assert.Throws<AccountingDomainException>(() => v.EnsureCanDelete());
            ForceStatus(v, VoucherStatus.Posted);
            Assert.Throws<AccountingDomainException>(() => v.EnsureCanDelete());
        }

        // Status transitions arrive with the posting engine; tests set the state directly through the property.
        private static void ForceStatus(Voucher v, VoucherStatus status) =>
            typeof(Voucher).GetProperty(nameof(Voucher.Status))!.SetValue(v, status);
    }
}
