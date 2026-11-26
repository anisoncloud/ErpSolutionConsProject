using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Services;
using Xunit;

namespace Erp.Modules.Accounting.Tests
{
    public class AccountTests
    {
        private static Account Root(AccountType type = AccountType.Asset, string code = "1") =>
            Account.CreateRoot(null, code, "Root", type);

        [Theory]
        [InlineData(AccountType.Asset, NormalBalance.Debit)]
        [InlineData(AccountType.Expense, NormalBalance.Debit)]
        [InlineData(AccountType.Liability, NormalBalance.Credit)]
        [InlineData(AccountType.Equity, NormalBalance.Credit)]
        [InlineData(AccountType.Income, NormalBalance.Credit)]
        public void Root_gets_normal_balance_from_type(AccountType type, NormalBalance expected)
        {
            var root = Root(type);
            Assert.Equal(expected, root.NormalBalance);
            Assert.True(root.IsGroup);
            Assert.True(root.IsSystem);
            Assert.False(root.IsPostingAllowed);
        }

        [Fact]
        public void Child_inherits_type_and_increments_level()
        {
            var root = Root(AccountType.Liability, "2");
            var child = Account.CreateChild(root, "2-1", "Payables", isGroup: false);

            Assert.Equal(AccountType.Liability, child.AccountType);
            Assert.Equal(NormalBalance.Credit, child.NormalBalance);
            Assert.Equal(2, child.Level);
            Assert.True(child.IsPostingAllowed);
            Assert.False(child.IsSystem);
        }

        [Fact]
        public void Posting_account_cannot_have_children()
        {
            var leaf = Account.CreateChild(Root(), "1-1", "Cash", isGroup: false);
            Assert.Throws<AccountingDomainException>(() => Account.CreateChild(leaf, "1-1-1", "X", false));
        }

        [Fact]
        public void Inactive_parent_cannot_have_children()
        {
            var group = Account.CreateChild(Root(), "1-1", "Current", isGroup: true);
            group.IsActive = false;
            Assert.Throws<AccountingDomainException>(() => Account.CreateChild(group, "1-1-1", "X", false));
        }

        [Fact]
        public void Depth_limit_is_enforced()
        {
            var node = Root();
            for (var level = 2; level <= Account.DefaultMaxDepth; level++)
                node = Account.CreateChild(node, $"1-{level}", $"L{level}", isGroup: true);

            Assert.Equal(Account.DefaultMaxDepth, node.Level);
            Assert.Throws<AccountingDomainException>(() => Account.CreateChild(node, "1-99", "Too deep", false));
        }

        [Theory]
        [InlineData("")]
        [InlineData("  ")]
        [InlineData("1--1")]
        [InlineData("-1")]
        [InlineData("1 1")]
        [InlineData("1_1")]
        public void Invalid_codes_are_rejected(string code)
        {
            Assert.Throws<AccountingDomainException>(() => Account.CreateChild(Root(), code, "Name", false));
        }

        [Fact]
        public void Blank_name_is_rejected()
        {
            Assert.Throws<AccountingDomainException>(() => Account.CreateChild(Root(), "1-1", " ", false));
        }

        [Fact]
        public void Code_and_currency_freeze_after_postings()
        {
            var acc = Account.CreateChild(Root(), "1-1", "Cash", false);
            acc.MarkHasPostings();

            Assert.Throws<AccountingDomainException>(() => acc.UpdateDetails("1-2", "Cash", null, "BDT"));
            Assert.Throws<AccountingDomainException>(() => acc.UpdateDetails("1-1", "Cash", null, "USD"));
            acc.UpdateDetails("1-1", "Renamed", null, "bdt"); // name change is still allowed
            Assert.Equal("Renamed", acc.Name);
        }

        [Fact]
        public void Bank_and_cash_flags_have_rules()
        {
            var asset = Account.CreateChild(Root(), "1-1", "Bank", false);
            Assert.Throws<AccountingDomainException>(() => asset.SetFlags(true, true, false, null));
            asset.SetFlags(true, false, false, null);
            Assert.True(asset.IsBankAccount);

            var liability = Account.CreateChild(Root(AccountType.Liability, "2"), "2-1", "Loan", false);
            Assert.Throws<AccountingDomainException>(() => liability.SetFlags(true, false, false, null));

            var group = Account.CreateChild(Root(), "1-2", "Group", true);
            Assert.Throws<AccountingDomainException>(() => group.SetFlags(false, false, true, null));
        }

        [Fact]
        public void Opening_balance_rules()
        {
            var acc = Account.CreateChild(Root(), "1-1", "Cash", false);
            Assert.Throws<AccountingDomainException>(() => acc.SetOpeningBalance(-1, DateTime.Today));
            Assert.Throws<AccountingDomainException>(() => acc.SetOpeningBalance(100, null));

            acc.SetOpeningBalance(100.12346m, new DateTime(2026, 7, 1, 13, 0, 0));
            Assert.Equal(100.1235m, acc.OpeningBalance);
            Assert.Equal(new DateTime(2026, 7, 1), acc.OpeningBalanceDate);

            acc.SetOpeningBalance(0, null);
            Assert.Null(acc.OpeningBalanceDate);

            var group = Account.CreateChild(Root(), "1-2", "Group", true);
            Assert.Throws<AccountingDomainException>(() => group.SetOpeningBalance(5, DateTime.Today));

            acc.SetOpeningBalance(50, DateTime.Today);
            acc.MarkHasPostings();
            Assert.Throws<AccountingDomainException>(() => acc.SetOpeningBalance(60, DateTime.Today));
        }

        [Fact]
        public void Group_flag_changes_are_guarded()
        {
            var acc = Account.CreateChild(Root(), "1-1", "Cash", false);
            acc.MarkHasPostings();
            Assert.Throws<AccountingDomainException>(() => acc.ChangeGroupFlag(true, false));

            var group = Account.CreateChild(Root(), "1-2", "Group", true);
            Assert.Throws<AccountingDomainException>(() => group.ChangeGroupFlag(false, hasChildren: true));
            group.ChangeGroupFlag(false, hasChildren: false);
            Assert.True(group.IsPostingAllowed);

            Assert.Throws<AccountingDomainException>(() => Root().ChangeGroupFlag(false, false));
        }

        [Fact]
        public void System_accounts_are_protected()
        {
            var root = Root();
            Assert.Throws<AccountingDomainException>(() => root.Deactivate(false));
            Assert.Throws<AccountingDomainException>(() => root.EnsureCanDelete(false));
            var other = Root(AccountType.Asset, "9");
            Assert.Throws<AccountingDomainException>(() => root.MoveTo(other, false, 1));
        }

        [Fact]
        public void Delete_and_deactivate_respect_children_and_postings()
        {
            var group = Account.CreateChild(Root(), "1-1", "Group", true);
            Assert.Throws<AccountingDomainException>(() => group.EnsureCanDelete(hasChildren: true));
            Assert.Throws<AccountingDomainException>(() => group.Deactivate(hasActiveChildren: true));
            group.EnsureCanDelete(false);

            var posted = Account.CreateChild(Root(), "1-2", "Cash", false);
            posted.MarkHasPostings();
            Assert.Throws<AccountingDomainException>(() => posted.EnsureCanDelete(false));
        }

        [Fact]
        public void Activate_requires_active_parent()
        {
            var acc = Account.CreateChild(Root(), "1-1", "Cash", false);
            acc.Deactivate(false);
            Assert.False(acc.IsActive);
            Assert.Throws<AccountingDomainException>(() => acc.Activate(parentIsActive: false));
            acc.Activate(true);
            Assert.True(acc.IsActive);
        }

        [Fact]
        public void Move_rules()
        {
            var assets = Root();
            var liabilities = Root(AccountType.Liability, "2");
            var groupA = Account.CreateChild(assets, "1-1", "A", true);
            var groupB = Account.CreateChild(assets, "1-2", "B", true);
            var leaf = Account.CreateChild(assets, "1-3", "Leaf", false);

            Assert.Throws<AccountingDomainException>(() => groupA.MoveTo(liabilities, false, 1)); // other type
            Assert.Throws<AccountingDomainException>(() => groupA.MoveTo(groupA, false, 1));      // itself
            Assert.Throws<AccountingDomainException>(() => groupA.MoveTo(groupB, true, 1));       // inside subtree
            Assert.Throws<AccountingDomainException>(() => groupA.MoveTo(leaf, false, 1));        // posting parent
            Assert.Throws<AccountingDomainException>(() => groupA.MoveTo(groupB, false, Account.DefaultMaxDepth)); // too deep

            groupA.MoveTo(groupB, false, 1);
            Assert.Equal(3, groupA.Level);
        }
    }

    public class AccountCodePolicyTests
    {
        private static Account Group(string code, int levels)
        {
            var node = Account.CreateRoot(null, "1", "Root", AccountType.Asset);
            for (var i = 2; i <= levels; i++) node = Account.CreateChild(node, code + i, "N", true);
            return node;
        }

        [Fact]
        public void First_child_of_root_is_one()
        {
            var root = Account.CreateRoot(null, "1", "Assets", AccountType.Asset);
            Assert.Equal("1-1", AccountCodePolicy.SuggestNext(root, Array.Empty<string>()));
        }

        [Fact]
        public void Next_follows_highest_sibling_ignoring_grandchildren_and_foreign_codes()
        {
            var root = Account.CreateRoot(null, "1", "Assets", AccountType.Asset);
            var siblings = new[] { "1-1", "1-4", "1-1-7", "2-9", "1-x" };
            Assert.Equal("1-5", AccountCodePolicy.SuggestNext(root, siblings));
        }

        [Fact]
        public void Codes_are_zero_padded_from_level_four()
        {
            var parent = Group("g", 3); // level 3, children are level 4
            Assert.Equal(3, parent.Level);
            Assert.Equal(parent.Code + "-001", AccountCodePolicy.SuggestNext(parent, Array.Empty<string>()));
        }

        [Fact]
        public void Root_level_suggestion_without_parent()
        {
            Assert.Equal("6", AccountCodePolicy.SuggestNext(null, new[] { "1", "2", "5" }));
        }
    }
}
