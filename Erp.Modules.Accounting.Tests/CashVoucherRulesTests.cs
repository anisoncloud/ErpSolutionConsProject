using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Services;
using Xunit;

namespace Erp.Modules.Accounting.Tests
{
    public class CashVoucherRulesTests
    {
        private static readonly Account Root = Account.CreateRoot(null, "1", "Assets", AccountType.Asset);

        private static Account Leaf(string code, bool cash = false, bool bank = false)
        {
            var a = Account.CreateChild(Root, code, "Acct " + code, isGroup: false);
            a.SetFlags(bank, cash, false, null);
            return a;
        }

        private static CounterLine C(int account, decimal amount) => new(account, amount);

        [Fact]
        public void Receipt_debits_cash_and_credits_counters()
        {
            var lines = CashVoucherRules.Build(VoucherType.Receipt, 1, new[] { C(10, 70), C(11, 30) });

            Assert.Equal(3, lines.Count);
            Assert.Equal(new VoucherLineInput(1, 100, 0), lines[0]);
            Assert.All(lines.Skip(1), l => Assert.Equal(0, l.Debit));
            Assert.Equal(100m, lines.Sum(l => l.Debit));
            Assert.Equal(100m, lines.Sum(l => l.Credit));
        }

        [Fact]
        public void Payment_credits_cash_and_debits_counters()
        {
            var lines = CashVoucherRules.Build(VoucherType.Payment, 1, new[] { C(10, 40) });

            Assert.Equal(new VoucherLineInput(1, 0, 40), lines[0]);
            Assert.Equal(40m, lines[1].Debit);
        }

        [Fact]
        public void Contra_needs_exactly_one_destination_that_differs_from_source()
        {
            Assert.Throws<AccountingDomainException>(() => CashVoucherRules.Build(VoucherType.Contra, 1, new[] { C(2, 5), C(3, 5) }));
            Assert.Throws<AccountingDomainException>(() => CashVoucherRules.Build(VoucherType.Contra, 1, new[] { C(1, 5) }));
            var lines = CashVoucherRules.Build(VoucherType.Contra, 1, new[] { C(2, 500) });
            Assert.Equal(0m, lines[0].Debit); // "from" is credited
            Assert.Equal(500m, lines[1].Debit); // "to" is debited
        }

        [Theory]
        [InlineData(0, 10, 5)]   // no cash account
        [InlineData(1, 0, 5)]    // no counter account
        [InlineData(1, 10, 0)]   // zero amount
        [InlineData(1, 10, -5)]  // negative amount
        [InlineData(1, 1, 5)]    // counter equals cash account
        public void Invalid_input_is_rejected(int cash, int counter, decimal amount) =>
            Assert.Throws<AccountingDomainException>(() => CashVoucherRules.Build(VoucherType.Receipt, cash, new[] { C(counter, amount) }));

        [Fact]
        public void Empty_counter_list_is_rejected() =>
            Assert.Throws<AccountingDomainException>(() => CashVoucherRules.Build(VoucherType.Payment, 1, Array.Empty<CounterLine>()));

        [Fact]
        public void Journal_is_not_a_cash_voucher() =>
            Assert.Throws<AccountingDomainException>(() => CashVoucherRules.Build(VoucherType.Journal, 1, new[] { C(2, 5) }));

        [Fact]
        public void Cash_side_must_be_a_cash_or_bank_account()
        {
            var ex = Assert.Throws<AccountingDomainException>(() =>
                CashVoucherRules.ValidateAccounts(VoucherType.Receipt, Leaf("1-1"), new[] { Leaf("4-1") }));
            Assert.Contains("not a cash or bank", ex.Message);
        }

        [Fact]
        public void Receipt_and_payment_reject_cash_or_bank_counters()
        {
            var ex = Assert.Throws<AccountingDomainException>(() =>
                CashVoucherRules.ValidateAccounts(VoucherType.Payment, Leaf("1-1", cash: true), new[] { Leaf("1-2", bank: true) }));
            Assert.Contains("contra", ex.Message);
            CashVoucherRules.ValidateAccounts(VoucherType.Payment, Leaf("1-1", cash: true), new[] { Leaf("5-1") });
        }

        [Fact]
        public void Contra_accepts_only_cash_or_bank_on_both_sides()
        {
            CashVoucherRules.ValidateAccounts(VoucherType.Contra, Leaf("1-1", cash: true), new[] { Leaf("1-2", bank: true) });
            Assert.Throws<AccountingDomainException>(() =>
                CashVoucherRules.ValidateAccounts(VoucherType.Contra, Leaf("1-1", cash: true), new[] { Leaf("5-1") }));
        }

        [Theory]
        [InlineData(VoucherType.Receipt)]
        [InlineData(VoucherType.Payment)]
        [InlineData(VoucherType.Contra)]
        public void Split_recovers_what_Build_produced(VoucherType type)
        {
            var counters = type == VoucherType.Contra ? new[] { C(2, 90) } : new[] { C(2, 60), C(3, 30) };
            var lines = CashVoucherRules.Build(type, 1, counters);

            var split = CashVoucherRules.Split(type, lines);

            Assert.NotNull(split);
            Assert.Equal(1, split!.Value.CashAccountId);
            Assert.Equal(counters.Select(c => (c.AccountId, c.Amount)), split.Value.Counters.Select(c => (c.AccountId, c.Amount)));
        }

        [Fact]
        public void Split_returns_null_for_a_journal_shape_that_does_not_fit()
        {
            var twoDebits = new[] { new VoucherLineInput(1, 10, 0), new VoucherLineInput(2, 10, 0), new VoucherLineInput(3, 0, 20) };
            Assert.Null(CashVoucherRules.Split(VoucherType.Receipt, twoDebits));
            Assert.Null(CashVoucherRules.Split(VoucherType.Journal, twoDebits));
        }

        [Fact]
        public void Built_lines_pass_voucher_invariants()
        {
            var lines = CashVoucherRules.Build(VoucherType.Receipt, 1, new[] { C(2, 12.5m), C(3, 7.25m) });
            var v = Voucher.Create(null, VoucherType.Receipt, new DateTime(2026, 7, 1), null, null, "BDT", 1m, lines, "alice");
            v.EnsureBalanced();
            Assert.Equal(19.75m, v.TotalDebit);
        }
    }
}
