using Erp.Core.Contracts.Accounting;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Erp.Modules.Accounting.Tests
{
    public class YearEndClosingTests
    {
        private const int RetainedEarnings = 900;
        private static YearEndClosing.Balance B(int id, AccountType type, decimal net) => new(id, id.ToString(), "A" + id, type, net);

        [Fact]
        public void Profit_zeroes_every_account_and_credits_retained_earnings()
        {
            // sales 1,000 (credit), rent 300 (debit), salaries 200 (debit)
            var r = YearEndClosing.Build(new[] { B(1, AccountType.Income, -1000), B(2, AccountType.Expense, 300), B(3, AccountType.Expense, 200) }, RetainedEarnings);

            Assert.Equal(1000m, r.Lines.Single(l => l.AccountId == 1).Debit);
            Assert.Equal(300m, r.Lines.Single(l => l.AccountId == 2).Credit);
            Assert.Equal(200m, r.Lines.Single(l => l.AccountId == 3).Credit);
            Assert.Equal(500m, r.Lines.Single(l => l.AccountId == RetainedEarnings).Credit);
            Assert.Equal(r.Lines.Sum(l => l.Debit), r.Lines.Sum(l => l.Credit));
            Assert.Equal(500m, r.NetProfit);
            Assert.Equal(1000m, r.TotalIncome);
            Assert.Equal(500m, r.TotalExpense);
        }

        [Fact]
        public void Loss_debits_retained_earnings()
        {
            var r = YearEndClosing.Build(new[] { B(1, AccountType.Income, -100), B(2, AccountType.Expense, 350) }, RetainedEarnings);
            Assert.Equal(250m, r.Lines.Single(l => l.AccountId == RetainedEarnings).Debit);
            Assert.Equal(-250m, r.NetProfit);
            Assert.Equal(r.Lines.Sum(l => l.Debit), r.Lines.Sum(l => l.Credit));
        }

        [Fact]
        public void Break_even_year_needs_no_retained_earnings_line()
        {
            var r = YearEndClosing.Build(new[] { B(1, AccountType.Income, -100), B(2, AccountType.Expense, 100) }, RetainedEarnings);
            Assert.DoesNotContain(r.Lines, l => l.AccountId == RetainedEarnings);
            Assert.Equal(0m, r.NetProfit);
        }

        [Fact]
        public void Contra_balances_on_the_wrong_side_are_closed_too()
        {
            // sales returns are income-type accounts with a debit balance
            var r = YearEndClosing.Build(new[] { B(1, AccountType.Income, -1000), B(2, AccountType.Income, 80) }, RetainedEarnings);
            Assert.Equal(80m, r.Lines.Single(l => l.AccountId == 2).Credit);
            Assert.Equal(920m, r.NetProfit);
        }

        [Fact]
        public void Only_income_and_expense_accounts_are_touched()
        {
            var r = YearEndClosing.Build(new[]
            {
                B(1, AccountType.Income, -100), B(2, AccountType.Asset, 5000), B(3, AccountType.Liability, -4000), B(4, AccountType.Equity, -1000)
            }, RetainedEarnings);
            Assert.All(r.Lines, l => Assert.Contains(l.AccountId, new[] { 1, RetainedEarnings }));
        }

        [Fact]
        public void Zero_balances_are_skipped_and_nothing_to_close_is_an_error()
        {
            Assert.Throws<AccountingDomainException>(() => YearEndClosing.Build(new[] { B(1, AccountType.Income, 0) }, RetainedEarnings));
            Assert.Throws<AccountingDomainException>(() => YearEndClosing.Build(Array.Empty<YearEndClosing.Balance>(), RetainedEarnings));
        }

        [Fact]
        public void Retained_earnings_cannot_be_a_profit_and_loss_account() =>
            Assert.Throws<AccountingDomainException>(() => YearEndClosing.Build(new[] { B(RetainedEarnings, AccountType.Income, -5) }, RetainedEarnings));

        [Fact]
        public void The_closing_lines_make_a_valid_voucher_that_marks_ledger_entries_as_closing()
        {
            var r = YearEndClosing.Build(new[] { B(1, AccountType.Income, -1000), B(2, AccountType.Expense, 400) }, RetainedEarnings);
            var v = Voucher.Create(null, VoucherType.YearEndClosing, new DateTime(2027, 6, 30), null, "Year-end closing", "BDT", 1m, r.Lines, "admin");
            v.Submit("admin");
            v.Approve("admin", allowSelfApproval: true);
            v.MarkPosted("YC-2026-27-00001", 12, "admin");

            Assert.Equal(VoucherStatus.Posted, v.Status);
            Assert.All(v.Lines, l => Assert.True(LedgerEntry.From(v, l, 12, "admin").IsClosing));
            Assert.Equal("YC", VoucherSequence.Prefix(VoucherType.YearEndClosing));
        }

        [Fact]
        public void Ordinary_vouchers_do_not_produce_closing_entries()
        {
            var v = Voucher.Create(null, VoucherType.Journal, DateTime.Today, null, null, "BDT", 1m,
                new[] { new VoucherLineInput(1, 10, 0), new VoucherLineInput(2, 0, 10) }, "a");
            v.Submit("a"); v.Approve("b", false); v.MarkPosted("JV-1", 1, "b");
            Assert.All(v.Lines, l => Assert.False(LedgerEntry.From(v, l, 1, "b").IsClosing));
        }
    }

    public class FiscalYearCloseTests
    {
        [Fact]
        public void A_year_closes_once()
        {
            var y = FiscalYear.Create(null, "2026-27", new DateTime(2026, 7, 1));
            Assert.False(y.IsClosed);
            y.Close("admin", 42);
            Assert.True(y.IsClosed);
            Assert.Equal(42, y.ClosingVoucherId);
            Assert.Equal("admin", y.ClosedBy);
            Assert.NotNull(y.ClosedAt);
            Assert.Throws<AccountingDomainException>(() => y.Close("admin", 43));
        }

        [Fact]
        public void Periods_of_a_closed_year_cannot_be_reopened()
        {
            var y = FiscalYear.Create(null, "2026-27", new DateTime(2026, 7, 1));
            var p = y.Periods.First();
            p.SoftClose("a");
            Assert.Throws<AccountingDomainException>(() => p.Reopen("a", "oops", yearClosed: true));
            p.Reopen("a", "late invoice", yearClosed: false);
            Assert.Equal(PeriodStatus.Open, p.Status);
        }
    }

    public class VoucherSourceTests
    {
        private static Voucher New() => Voucher.Create(null, VoucherType.Journal, DateTime.Today, null, null, "BDT", 1m,
            new[] { new VoucherLineInput(1, 10, 0), new VoucherLineInput(2, 0, 10) }, "sys");

        [Fact]
        public void Source_is_recorded_once()
        {
            var v = New();
            v.SetSource(" payroll ", " 2026-07 ");
            Assert.Equal("payroll", v.SourceModule);
            Assert.Equal("2026-07", v.SourceKey);
            Assert.Throws<AccountingDomainException>(() => v.SetSource("payroll", "other"));
        }

        [Theory]
        [InlineData("", "k")]
        [InlineData("m", " ")]
        public void Source_needs_module_and_key(string module, string key) =>
            Assert.Throws<AccountingDomainException>(() => New().SetSource(module, key));
    }

    public class ChartTemplateTests
    {
        private static Dictionary<AccountType, Account> Roots() => new()
        {
            [AccountType.Asset] = Account.CreateRoot(null, "1", "Assets", AccountType.Asset),
            [AccountType.Liability] = Account.CreateRoot(null, "2", "Liabilities", AccountType.Liability),
            [AccountType.Equity] = Account.CreateRoot(null, "3", "Equity", AccountType.Equity),
            [AccountType.Income] = Account.CreateRoot(null, "4", "Income", AccountType.Income),
            [AccountType.Expense] = Account.CreateRoot(null, "5", "Expenses", AccountType.Expense)
        };

        [Fact]
        public void Template_builds_a_valid_tree_with_unique_codes()
        {
            var accounts = ChartTemplates.Build(Roots());

            Assert.Equal(ChartTemplates.AccountCount, accounts.Count);
            Assert.Equal(accounts.Count, accounts.Select(a => a.Code).Distinct().Count());
            Assert.All(accounts, a => Assert.True(a.Level is >= 2 and <= 6));
        }

        [Fact]
        public void Template_has_what_the_other_modules_need()
        {
            var accounts = ChartTemplates.Build(Roots());
            Assert.Contains(accounts, a => a.IsCashAccount);
            Assert.Contains(accounts, a => a.IsBankAccount);
            Assert.Equal(2, accounts.Count(a => a.IsControlAccount));
            Assert.Contains(accounts, a => a.AccountType == AccountType.Asset && a.IsControlAccount);       // receivables
            Assert.Contains(accounts, a => a.AccountType == AccountType.Liability && a.IsControlAccount);   // payables
            Assert.Contains(accounts, a => a.Name == "Retained Earnings" && a.AccountType == AccountType.Equity && !a.IsGroup);
            Assert.Contains(accounts, a => a.Name.StartsWith("VAT Payable"));
            Assert.Contains(accounts, a => a.Name.StartsWith("VAT Receivable"));
            Assert.Contains(accounts, a => a.Name.StartsWith("VDS Payable"));
        }

        [Fact]
        public void Groups_are_not_postable_and_leaves_are()
        {
            var accounts = ChartTemplates.Build(Roots());
            Assert.All(accounts.Where(a => a.IsGroup), a => Assert.False(a.IsPostingAllowed));
            Assert.All(accounts.Where(a => !a.IsGroup), a => Assert.True(a.IsPostingAllowed));
        }

        [Fact]
        public void Template_needs_all_five_roots()
        {
            var roots = Roots();
            roots.Remove(AccountType.Equity);
            Assert.Throws<AccountingDomainException>(() => ChartTemplates.Build(roots));
        }
    }

    public class EventPublisherTests
    {
        private record Recorder(List<string> Calls, string Name, bool Throws = false) : IAccountingEventHandler<VoucherPosted>
        {
            public Task HandleAsync(VoucherPosted e, CancellationToken ct = default)
            {
                Calls.Add($"{Name}:{e.VoucherNo}");
                return Throws ? throw new InvalidOperationException("boom") : Task.CompletedTask;
            }
        }

        private static VoucherPosted Event() => new(1, "JV-1", "Journal", DateTime.Today, 10m, null, null, null, "a", DateTime.UtcNow);

        [Fact]
        public async Task All_handlers_run_and_a_failing_one_does_not_stop_the_others()
        {
            var calls = new List<string>();
            var services = new ServiceCollection();
            services.AddSingleton<IAccountingEventHandler<VoucherPosted>>(new Recorder(calls, "first", Throws: true));
            services.AddSingleton<IAccountingEventHandler<VoucherPosted>>(new Recorder(calls, "second"));
            var publisher = new AccountingEventPublisher(services.BuildServiceProvider(), NullLogger<AccountingEventPublisher>.Instance);

            await publisher.PublishAsync(Event());   // must not throw

            Assert.Equal(new[] { "first:JV-1", "second:JV-1" }, calls);
        }

        [Fact]
        public async Task Publishing_with_no_handlers_is_fine()
        {
            var publisher = new AccountingEventPublisher(new ServiceCollection().BuildServiceProvider(), NullLogger<AccountingEventPublisher>.Instance);
            await publisher.PublishAsync(new PeriodLocked(1, "Jul 2026", 1, "HardLocked", "a", DateTime.UtcNow));
        }

        [Fact]
        public async Task Only_handlers_of_that_event_type_are_called()
        {
            var calls = new List<string>();
            var services = new ServiceCollection();
            services.AddSingleton<IAccountingEventHandler<VoucherPosted>>(new Recorder(calls, "posted"));
            var publisher = new AccountingEventPublisher(services.BuildServiceProvider(), NullLogger<AccountingEventPublisher>.Instance);

            await publisher.PublishAsync(new PeriodLocked(1, "Jul 2026", 1, "HardLocked", "a", DateTime.UtcNow));

            Assert.Empty(calls);
        }
    }

    public class PermissionTests
    {
        [Fact]
        public void New_permissions_are_registered()
        {
            Assert.Contains(AccountingPermissions_YearClose, Security.AccountingPermissions.All);
            Assert.Contains(Security.AccountingPermissions.AuditView, Security.AccountingPermissions.All);
        }

        private const string AccountingPermissions_YearClose = Security.AccountingPermissions.YearClose;
    }
}
