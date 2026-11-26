using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Services;
using Xunit;

namespace Erp.Modules.Accounting.Tests
{
    public class ReportBuilderTests
    {
        private static readonly DateTime From = new(2026, 7, 1);
        private static readonly DateTime To = new(2026, 7, 31);

        private readonly Account _assets = Root(1, "1", AccountType.Asset);
        private readonly Account _liab = Root(2, "2", AccountType.Liability);
        private readonly Account _equity = Root(3, "3", AccountType.Equity);
        private readonly Account _income = Root(4, "4", AccountType.Income);
        private readonly Account _expense = Root(5, "5", AccountType.Expense);
        private readonly Account _cash, _bank, _loan, _capital, _sales, _rent;

        public ReportBuilderTests()
        {
            _cash = Leaf(10, _assets, "1-1", "Cash");
            _bank = Leaf(11, _assets, "1-2", "Bank");
            _loan = Leaf(20, _liab, "2-1", "Loan");
            _capital = Leaf(30, _equity, "3-1", "Capital");
            _sales = Leaf(40, _income, "4-1", "Sales");
            _rent = Leaf(50, _expense, "5-1", "Rent");
        }

        private static Account Root(int id, string code, AccountType type)
        {
            var a = Account.CreateRoot(null, code, "Root" + code, type);
            a.Id = id;
            return a;
        }

        private static Account Leaf(int id, Account parent, string code, string name)
        {
            var a = Account.CreateChild(parent, code, name, isGroup: false);
            a.Id = id;
            return a;
        }

        private List<Account> All => new() { _assets, _liab, _equity, _income, _expense, _cash, _bank, _loan, _capital, _sales, _rent };

        private static AccountTotals T(Account a, decimal openDr = 0, decimal openCr = 0, decimal dr = 0, decimal cr = 0) =>
            new() { AccountId = a.Id, OpenDebit = openDr, OpenCredit = openCr, PeriodDebit = dr, PeriodCredit = cr };

        // ---- trial balance ----

        [Fact]
        public void Trial_balance_splits_opening_movement_and_closing()
        {
            var tb = ReportBuilder.TrialBalance(All, new[]
            {
                T(_cash, openDr: 1000, dr: 500, cr: 200),   // closing 1300 Dr
                T(_capital, openCr: 1000, cr: 300),          // closing 1300 Cr
            }, From, To, hideZero: true);

            var cash = tb.Rows.Single(r => r.AccountId == _cash.Id);
            Assert.Equal((1000m, 0m, 500m, 200m, 1300m, 0m),
                (cash.OpeningDebit, cash.OpeningCredit, cash.PeriodDebit, cash.PeriodCredit, cash.ClosingDebit, cash.ClosingCredit));
            var cap = tb.Rows.Single(r => r.AccountId == _capital.Id);
            Assert.Equal((0m, 1000m, 300m, 1300m), (cap.OpeningDebit, cap.OpeningCredit, cap.PeriodCredit, cap.ClosingCredit));
            Assert.True(tb.IsBalanced);
        }

        [Fact]
        public void Trial_balance_flags_an_unbalanced_ledger()
        {
            var tb = ReportBuilder.TrialBalance(All, new[] { T(_cash, dr: 100), T(_capital, cr: 90) }, From, To, true);
            Assert.False(tb.IsBalanced);
        }

        [Fact]
        public void Trial_balance_hides_zero_rows_only_when_asked()
        {
            var totals = new[] { T(_cash, dr: 100), T(_capital, cr: 100) };
            Assert.Equal(2, ReportBuilder.TrialBalance(All, totals, From, To, hideZero: true).Rows.Count);
            Assert.Equal(6, ReportBuilder.TrialBalance(All, totals, From, To, hideZero: false).Rows.Count); // all six leaf accounts
        }

        [Fact]
        public void Trial_balance_orders_by_code_and_groups_under_the_root()
        {
            var tb = ReportBuilder.TrialBalance(All, new[] { T(_rent, dr: 5), T(_cash, dr: 5), T(_bank, dr: 5) }, From, To, true);
            Assert.Equal(new[] { "1-1", "1-2", "5-1" }, tb.Rows.Select(r => r.Code));
            Assert.Equal("Root1", tb.Rows[0].Section);
        }

        // ---- opening balances ----

        [Fact]
        public void Opening_balance_dated_before_the_range_counts_as_opening()
        {
            _cash.SetOpeningBalance(750, From.AddDays(-30));
            var merged = ReportBuilder.ApplyOpeningBalances(All, Array.Empty<AccountTotals>(), From, To);
            var t = merged.Single(x => x.AccountId == _cash.Id);
            Assert.Equal(750m, t.OpenDebit);
            Assert.Equal(0m, t.PeriodDebit);
        }

        [Fact]
        public void Opening_balance_dated_on_the_first_day_is_opening_not_movement()
        {
            _cash.SetOpeningBalance(750, From);
            var t = ReportBuilder.ApplyOpeningBalances(All, Array.Empty<AccountTotals>(), From, To).Single();
            Assert.Equal(750m, t.OpenDebit);
            Assert.Equal(0m, t.PeriodDebit);
        }

        [Fact]
        public void Opening_balance_dated_inside_the_range_is_movement()
        {
            _cash.SetOpeningBalance(750, From.AddDays(10));
            var t = ReportBuilder.ApplyOpeningBalances(All, Array.Empty<AccountTotals>(), From, To).Single();
            Assert.Equal(0m, t.OpenDebit);
            Assert.Equal(750m, t.PeriodDebit);
        }

        [Fact]
        public void Opening_balance_after_the_range_is_ignored()
        {
            _cash.SetOpeningBalance(750, To.AddDays(5));
            Assert.All(ReportBuilder.ApplyOpeningBalances(All, Array.Empty<AccountTotals>(), From, To),
                t => Assert.Equal(0m, t.OpenDebit + t.PeriodDebit));
        }

        [Fact]
        public void Credit_normal_account_opening_balance_lands_on_the_credit_side_and_merges_with_ledger_totals()
        {
            _capital.SetOpeningBalance(1000, From.AddDays(-30));
            var merged = ReportBuilder.ApplyOpeningBalances(All, new[] { T(_capital, openCr: 50, cr: 20) }, From, To);
            var t = merged.Single(x => x.AccountId == _capital.Id);
            Assert.Equal(1050m, t.OpenCredit);
            Assert.Equal(20m, t.PeriodCredit);
        }

        // ---- income statement ----

        [Fact]
        public void Income_statement_uses_period_movement_only()
        {
            var stmt = ReportBuilder.IncomeStatement(All, new[]
            {
                T(_sales, openCr: 9999, cr: 1200, dr: 200),  // 1000 net income in the period; carried-in balance ignored
                T(_rent, dr: 300, cr: 50),                    // 250 net expense
                T(_cash, dr: 5000)                            // not a P&L account
            }, From, To);

            Assert.Equal(1000m, stmt.TotalIncome);
            Assert.Equal(250m, stmt.TotalExpenses);
            Assert.Equal(750m, stmt.NetProfit);
            Assert.Single(stmt.Income);
            Assert.Single(stmt.Expenses);
        }

        [Fact]
        public void Income_statement_reports_a_loss_as_negative()
        {
            var stmt = ReportBuilder.IncomeStatement(All, new[] { T(_sales, cr: 100), T(_rent, dr: 160) }, From, To);
            Assert.Equal(-60m, stmt.NetProfit);
        }

        // ---- balance sheet ----

        [Fact]
        public void Balance_sheet_balances_when_the_ledger_balances_and_shows_current_earnings()
        {
            // capital 1000 in (Dr cash), sale 300 cash, rent 100 cash
            var bs = ReportBuilder.BalanceSheet(All, new[]
            {
                T(_cash, dr: 1000 + 300, cr: 100),
                T(_capital, cr: 1000),
                T(_sales, cr: 300),
                T(_rent, dr: 100),
            }, To);

            Assert.Equal(1200m, bs.TotalAssets);
            Assert.Equal(1000m, bs.Equity.Sum(l => l.Amount));
            Assert.Equal(200m, bs.CurrentEarnings);
            Assert.Equal(1200m, bs.TotalEquity + bs.TotalLiabilities);
            Assert.True(bs.IsBalanced);
        }

        [Fact]
        public void Balance_sheet_includes_opening_balances_and_carried_in_amounts()
        {
            var bs = ReportBuilder.BalanceSheet(All, new[] { T(_cash, openDr: 400, dr: 100), T(_loan, openCr: 500) }, To);
            Assert.Equal(500m, bs.TotalAssets);
            Assert.Equal(500m, bs.TotalLiabilities);
            Assert.True(bs.IsBalanced);
        }

        [Fact]
        public void Balance_sheet_reports_a_difference_when_the_ledger_does_not_balance()
        {
            var bs = ReportBuilder.BalanceSheet(All, new[] { T(_cash, dr: 100), T(_loan, cr: 60) }, To);
            Assert.False(bs.IsBalanced);
            Assert.Equal(40m, bs.Difference);
        }

        // ---- general ledger ----

        private static LedgerEntryDto E(DateTime date, string no, decimal dr, decimal cr) =>
            new() { Date = date, VoucherId = 1, VoucherNo = no, Debit = dr, Credit = cr };

        [Fact]
        public void General_ledger_keeps_a_running_balance_from_the_opening()
        {
            var gl = ReportBuilder.GeneralLedger(_cash, opening: 100, new[]
            {
                E(From.AddDays(1), "RV-1", 50, 0),
                E(From.AddDays(2), "PY-1", 0, 120),
                E(From.AddDays(2), "RV-2", 10, 0),
            }, From, To, truncated: false);

            Assert.Equal(new[] { 150m, 30m, 40m }, gl.Rows.Select(r => r.Balance));
            Assert.Equal(60m, gl.TotalDebit);
            Assert.Equal(120m, gl.TotalCredit);
            Assert.Equal(40m, gl.ClosingBalance);
        }

        [Fact]
        public void General_ledger_shows_an_in_range_opening_balance_as_the_first_row()
        {
            _cash.SetOpeningBalance(500, From.AddDays(3));
            var gl = ReportBuilder.GeneralLedger(_cash, opening: 0, new[] { E(From.AddDays(5), "RV-1", 20, 0) }, From, To, false);

            Assert.Equal("Opening", gl.Rows[0].VoucherNo);
            Assert.Equal(From.AddDays(3), gl.Rows[0].Date);
            Assert.Equal(520m, gl.ClosingBalance);
        }

        [Fact]
        public void General_ledger_credit_balance_is_negative()
        {
            var gl = ReportBuilder.GeneralLedger(_loan, 0, new[] { E(From, "JV-1", 0, 80) }, From, To, false);
            Assert.Equal(-80m, gl.ClosingBalance);
        }
    }
}
