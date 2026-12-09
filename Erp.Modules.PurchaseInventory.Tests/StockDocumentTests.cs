using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Services;
using Xunit;

namespace Erp.Modules.PurchaseInventory.Tests
{
    public class StockIssueTests
    {
        private static readonly DateTime Today = new(2026, 12, 3);

        private static StockIssue Draft()
        {
            var issue = StockIssue.Create("ISS-1", 1, Today, "Maintenance", null, Today, "a");
            issue.SetLines(new[] { new IssueLineInput(1, 2) }, "a");
            return issue;
        }

        [Fact]
        public void Header_and_lines_are_validated()
        {
            Assert.Throws<PiDomainException>(() => StockIssue.Create("ISS-1", 0, Today, "x", null, Today, null));
            Assert.Throws<PiDomainException>(() => StockIssue.Create("ISS-1", 1, Today, " ", null, Today, null));
            Assert.Throws<PiDomainException>(() => StockIssue.Create("ISS-1", 1, Today.AddDays(1), "x", null, Today, null));
            var issue = Draft();
            Assert.Throws<PiDomainException>(() => issue.SetLines(new[] { new IssueLineInput(1, 0) }, null));
            Assert.Throws<PiDomainException>(() => issue.SetLines(new[] { new IssueLineInput(1, 1), new IssueLineInput(1, 1) }, null));
            Assert.Throws<PiDomainException>(() => issue.SetLines(Array.Empty<IssueLineInput>(), null));
        }

        [Fact]
        public void A_posted_issue_is_frozen_and_can_only_be_reversed()
        {
            var issue = Draft();
            Assert.Throws<PiDomainException>(() => issue.MarkReversed("wrong", "a"));
            issue.MarkPosted("a", Today);
            Assert.Throws<PiDomainException>(() => issue.MarkPosted("a", Today));
            Assert.Throws<PiDomainException>(() => issue.Cancel("wrong", "a"));
            Assert.Throws<PiDomainException>(() => issue.SetLines(new[] { new IssueLineInput(1, 1) }, null));
            issue.MarkReversed("wrong item", "a");
            Assert.Equal(StockIssueStatus.Reversed, issue.Status);
        }
    }

    public class StockAdjustmentTests
    {
        private static readonly DateTime Today = new(2026, 12, 3);

        private static StockAdjustment Draft()
        {
            var a = StockAdjustment.Create("ADJ-1", 1, Today, "count difference", Today, "alice");
            a.SetLines(new[] { new AdjustmentLineInput(1, 5, 10), new AdjustmentLineInput(2, -3, 99) }, "alice");
            return a;
        }

        [Fact]
        public void A_reason_and_a_real_change_are_required()
        {
            Assert.Throws<PiDomainException>(() => StockAdjustment.Create("ADJ-1", 1, Today, "", Today, null));
            var a = Draft();
            Assert.Throws<PiDomainException>(() => a.SetLines(new[] { new AdjustmentLineInput(1, 0, 1) }, null));
            Assert.Throws<PiDomainException>(() => a.SetLines(new[] { new AdjustmentLineInput(1, 1, -1) }, null));
            Assert.Equal(0, a.Lines.Single(l => l.ProductId == 2).UnitCost);   // removals take no entered cost
        }

        [Fact]
        public void The_preparer_cannot_approve_and_approval_posts()
        {
            var a = Draft();
            Assert.Throws<PiDomainException>(() => a.Approve("bob", false, Today));
            a.Submit("alice", Today);
            Assert.Throws<PiDomainException>(() => a.Approve("alice", false, Today));
            Assert.Equal(StockAdjustmentStatus.Submitted, a.Status);
            a.Approve("bob", false, Today);
            Assert.Equal(StockAdjustmentStatus.Posted, a.Status);
            Assert.Throws<PiDomainException>(() => a.Cancel("late", "alice"));
        }

        [Fact]
        public void Sending_back_returns_it_to_draft()
        {
            var a = Draft();
            a.Submit("alice", Today);
            a.Reject("recount", "bob");
            Assert.Equal(StockAdjustmentStatus.Draft, a.Status);
            Assert.Equal("recount", a.RejectionReason);
        }
    }

    public class StockIssueCostTests
    {
        [Fact]
        public void Issuing_leaves_at_the_average()
        {
            var b = new StockBalance();
            b.Receive(10, 10);
            b.Receive(30, 14);
            Assert.Equal(130, b.Issue(10));
            Assert.Equal(30, b.Quantity);
            Assert.Equal(13, b.AverageCost);
        }

        [Fact]
        public void Issuing_everything_in_pieces_leaves_nothing_behind()
        {
            var b = new StockBalance();
            b.Receive(3, 3.3333m);   // 10.00
            var total = b.Issue(1) + b.Issue(1) + b.Issue(1);
            Assert.Equal(10m, total);
            Assert.Equal(0, b.Quantity);
            Assert.Equal(0, b.Value);
        }

        [Fact]
        public void Stock_never_goes_below_zero_and_a_return_restores_the_value()
        {
            var b = new StockBalance();
            b.Receive(5, 10);
            Assert.Throws<PiDomainException>(() => b.Issue(6));
            var value = b.Issue(2);
            b.PutBack(2, value);
            Assert.Equal(5, b.Quantity);
            Assert.Equal(50, b.Value);
        }
    }

    public class StockCsvTests
    {
        [Fact]
        public void Text_is_quoted_and_formulas_are_defused_but_numbers_are_not()
        {
            var csv = StockCsv.Write(new[] { "Name", "Qty" }, new[] { new object?[] { "=1+1, \"x\"", -2.5m } });
            Assert.Contains("\"'=1+1, \"\"x\"\"\",-2.5", csv);
        }
    }
}
