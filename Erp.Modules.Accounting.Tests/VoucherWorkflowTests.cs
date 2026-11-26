using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Xunit;

namespace Erp.Modules.Accounting.Tests
{
    public class VoucherWorkflowTests
    {
        private static Voucher NewVoucher() =>
            Voucher.Create(null, VoucherType.Journal, new DateTime(2026, 7, 15), "REF", "Test", "BDT", 1m,
                new[] { new VoucherLineInput(10, 100, 0, "rent"), new VoucherLineInput(20, 0, 100) }, "alice");

        private static Voucher Approved()
        {
            var v = NewVoucher();
            v.Submit("alice");
            v.Approve("bob", false);
            return v;
        }

        [Fact]
        public void Submit_moves_draft_to_pending()
        {
            var v = NewVoucher();
            v.Submit("alice");
            Assert.Equal(VoucherStatus.PendingApproval, v.Status);
            Assert.False(v.IsEditable);
        }

        [Fact]
        public void Only_a_draft_can_be_submitted()
        {
            var v = NewVoucher();
            v.Submit("alice");
            Assert.Throws<AccountingDomainException>(() => v.Submit("alice"));
        }

        [Fact]
        public void Maker_cannot_approve_own_voucher()
        {
            var v = NewVoucher();
            v.Submit("alice");
            var ex = Assert.Throws<AccountingDomainException>(() => v.Approve("ALICE", false));
            Assert.Contains("someone else", ex.Message);
            Assert.Equal(VoucherStatus.PendingApproval, v.Status);
        }

        [Fact]
        public void Self_approval_works_when_explicitly_allowed()
        {
            var v = NewVoucher();
            v.Submit("alice");
            v.Approve("alice", true);
            Assert.Equal(VoucherStatus.Approved, v.Status);
        }

        [Fact]
        public void Reject_needs_a_reason_and_returns_voucher_to_editing()
        {
            var v = NewVoucher();
            v.Submit("alice");
            Assert.Throws<AccountingDomainException>(() => v.Reject("bob", " "));
            v.Reject("bob", "wrong account");
            Assert.Equal(VoucherStatus.Rejected, v.Status);
            Assert.True(v.IsEditable);

            v.UpdateDraft(v.VoucherDate, null, null, "BDT", 1m, new[] { new VoucherLineInput(10, 5, 0), new VoucherLineInput(20, 0, 5) }, "alice");
            Assert.Equal(VoucherStatus.Draft, v.Status);
        }

        [Fact]
        public void Cannot_post_unless_approved()
        {
            var v = NewVoucher();
            Assert.Throws<AccountingDomainException>(() => v.MarkPosted("JV-2026-00001", 1, "bob"));
        }

        [Fact]
        public void Posting_records_number_period_and_locks_the_voucher()
        {
            var v = Approved();
            v.MarkPosted("JV-2026-00001", 7, "bob");

            Assert.Equal(VoucherStatus.Posted, v.Status);
            Assert.Equal("JV-2026-00001", v.VoucherNo);
            Assert.Equal(7, v.FiscalPeriodId);
            Assert.Throws<AccountingDomainException>(() =>
                v.UpdateDraft(v.VoucherDate, null, null, "BDT", 1m, new[] { new VoucherLineInput(10, 1, 0), new VoucherLineInput(20, 0, 1) }, "x"));
            Assert.Throws<AccountingDomainException>(() => v.EnsureCanDelete());
        }

        [Fact]
        public void Reversal_swaps_sides_and_links_back()
        {
            var v = Approved();
            v.MarkPosted("JV-2026-00001", 7, "bob");

            var mirror = v.CreateReversal(new DateTime(2026, 7, 20), "typo", "carol");

            Assert.Equal(VoucherStatus.Approved, mirror.Status);
            Assert.Equal(v.Id, mirror.ReversesVoucherId);
            Assert.Equal(0m, mirror.Lines.First().Debit);
            Assert.Equal(100m, mirror.Lines.First().Credit);
            Assert.Equal(100m, mirror.Lines.Last().Debit);
            Assert.Contains("JV-2026-00001", mirror.Narration);
            Assert.Equal(0m, mirror.Difference);
        }

        [Fact]
        public void Reversal_is_only_for_posted_vouchers_and_cannot_be_chained()
        {
            Assert.Throws<AccountingDomainException>(() => NewVoucher().CreateReversal(DateTime.Today, null, "x"));

            var v = Approved();
            v.MarkPosted("JV-2026-00001", 7, "bob");
            var mirror = v.CreateReversal(DateTime.Today, null, "carol");
            mirror.MarkPosted("JV-2026-00002", 7, "carol");
            Assert.Throws<AccountingDomainException>(() => mirror.CreateReversal(DateTime.Today, null, "carol"));
        }

        [Fact]
        public void A_voucher_can_be_reversed_only_once()
        {
            var v = Approved();
            v.MarkPosted("JV-2026-00001", 7, "bob");
            v.MarkReversed(99, "carol");
            Assert.Equal(VoucherStatus.Reversed, v.Status);
            Assert.Equal(99, v.ReversedByVoucherId);
            Assert.Throws<AccountingDomainException>(() => v.MarkReversed(100, "carol"));
        }

        [Fact]
        public void Voucher_number_format_is_prefix_year_and_padded_sequence()
        {
            Assert.Equal("JV-FY2026-00042", VoucherSequence.Format(VoucherType.Journal, "FY2026", 42));
            var seq = VoucherSequence.Create(null, VoucherType.Journal, 1);
            Assert.Equal(1, seq.Next());
            Assert.Equal(2, seq.Next());
        }
    }
}
