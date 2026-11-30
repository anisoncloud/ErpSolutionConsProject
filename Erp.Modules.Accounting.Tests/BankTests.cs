using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Services;
using Xunit;

namespace Erp.Modules.Accounting.Tests
{
    public class BankMatcherTests
    {
        private static readonly DateTime D = new(2026, 8, 10);
        private static MatchLine L(int id, int day, decimal amount, string? reference = null) => new(id, D.AddDays(day), reference, amount);
        private static MatchEntry E(int id, int day, decimal net, string? reference = null) => new(id, D.AddDays(day), reference, net);

        [Fact]
        public void Same_amount_inside_the_window_matches()
        {
            var pairs = BankMatcher.AutoMatch(new[] { L(1, 0, -500) }, new[] { E(10, -3, -500) }, 5);
            Assert.Equal(new MatchPair(1, 10), Assert.Single(pairs));
        }

        [Fact]
        public void Outside_the_window_or_different_amount_does_not_match()
        {
            Assert.Empty(BankMatcher.AutoMatch(new[] { L(1, 0, -500) }, new[] { E(10, -6, -500) }, 5));
            Assert.Empty(BankMatcher.AutoMatch(new[] { L(1, 0, -500) }, new[] { E(10, 0, -500.01m) }, 5));
        }

        [Fact]
        public void Direction_matters()
        {
            Assert.Empty(BankMatcher.AutoMatch(new[] { L(1, 0, 500) }, new[] { E(10, 0, -500) }, 5));
        }

        [Fact]
        public void Reference_breaks_a_tie_between_equal_amounts()
        {
            var pairs = BankMatcher.AutoMatch(new[] { L(1, 0, -100, "000123") },
                new[] { E(10, 0, -100, "555"), E(11, -2, -100, "123") }, 5);
            Assert.Equal(new MatchPair(1, 11), Assert.Single(pairs));   // leading zeros ignored
        }

        [Fact]
        public void Conflicting_references_are_not_matched()
        {
            Assert.Empty(BankMatcher.AutoMatch(new[] { L(1, 0, -100, "111") }, new[] { E(10, 0, -100, "222") }, 5));
        }

        [Fact]
        public void A_line_without_reference_matches_an_entry_with_one()
        {
            Assert.Single(BankMatcher.AutoMatch(new[] { L(1, 0, -100) }, new[] { E(10, 0, -100, "222") }, 5));
        }

        [Fact]
        public void Equidistant_look_alikes_are_left_for_a_human()
        {
            var pairs = BankMatcher.AutoMatch(new[] { L(1, 0, -100) }, new[] { E(10, -2, -100), E(11, 2, -100) }, 5);
            Assert.Empty(pairs);
        }

        [Fact]
        public void Nearest_date_wins_when_it_is_unique()
        {
            var pairs = BankMatcher.AutoMatch(new[] { L(1, 0, -100) }, new[] { E(10, -4, -100), E(11, -1, -100) }, 5);
            Assert.Equal(11, Assert.Single(pairs).EntryId);
        }

        [Fact]
        public void An_entry_is_used_once()
        {
            var pairs = BankMatcher.AutoMatch(new[] { L(1, 0, -100), L(2, 1, -100) }, new[] { E(10, 0, -100) }, 5);
            Assert.Single(pairs);
        }

        [Fact]
        public void Manual_matches_must_balance()
        {
            BankMatcher.EnsureBalanced(new[] { L(1, 0, 300) }, new[] { E(10, 0, 100), E(11, 0, 200) });                 // merge
            BankMatcher.EnsureBalanced(new[] { L(1, 0, 100), L(2, 0, 200) }, new[] { E(10, 0, 300) });                 // split
            Assert.Throws<AccountingDomainException>(() => BankMatcher.EnsureBalanced(new[] { L(1, 0, 300) }, new[] { E(10, 0, 299) }));
            Assert.Throws<AccountingDomainException>(() => BankMatcher.EnsureBalanced(new[] { L(1, 0, 300) }, Array.Empty<MatchEntry>()));
        }
    }

    public class BankReconcilerTests
    {
        private static readonly DateTime D = new(2026, 8, 10);

        [Fact]
        public void Classic_reconciliation_balances()
        {
            // books: 10,000 opening + deposit in transit 2,000 - cheque outstanding 500 - bank charge not booked 50 = 11,450
            // bank: 9,950 (opening 10,000 - charge 50) ... plus 2,000 transit - 500 outstanding = 11,450
            var f = BankReconciler.Compute(
                statementBalance: 9_950m, glBalance: 11_500m,
                unclearedEntries: new[] { new MatchEntry(1, D, null, 2_000m), new MatchEntry(2, D, "101", -500m) },
                unrecordedLines: new[] { new MatchLine(9, D, null, -50m) });

            Assert.Equal(2_000m, f.DepositsInTransit);
            Assert.Equal(500m, f.OutstandingPayments);
            Assert.Equal(0m, f.UnrecordedDeposits);
            Assert.Equal(50m, f.UnrecordedWithdrawals);
            Assert.Equal(11_450m, f.AdjustedBankBalance);
            Assert.Equal(11_450m, f.AdjustedBookBalance);
            Assert.Equal(0m, f.Difference);
        }

        [Fact]
        public void Interest_the_bank_credited_is_added_to_the_books()
        {
            var f = BankReconciler.Compute(1_020m, 1_000m, Array.Empty<MatchEntry>(), new[] { new MatchLine(1, D, null, 20m) });
            Assert.Equal(20m, f.UnrecordedDeposits);
            Assert.Equal(0m, f.Difference);
        }

        [Fact]
        public void A_missing_item_shows_as_a_difference()
        {
            var f = BankReconciler.Compute(1_000m, 1_100m, Array.Empty<MatchEntry>(), Array.Empty<MatchLine>());
            Assert.Equal(-100m, f.Difference);
        }

        [Fact]
        public void Completing_needs_a_zero_difference()
        {
            var bad = BankReconciler.Compute(1_000m, 1_100m, Array.Empty<MatchEntry>(), Array.Empty<MatchLine>());
            Assert.Throws<AccountingDomainException>(() => BankReconciliation.Complete(null, 1, 1, D, bad, "a"));
            var good = BankReconciler.Compute(1_000m, 1_000m, Array.Empty<MatchEntry>(), Array.Empty<MatchLine>());
            Assert.Equal(1_000m, BankReconciliation.Complete(null, 1, 1, D, good, "a").StatementBalance);
        }
    }

    public class BankStatementParserTests
    {
        private readonly CsvBankStatementParser _parser = new();

        [Fact]
        public void Debit_credit_columns_become_signed_amounts()
        {
            var r = _parser.Parse("Date,Description,Cheque No,Debit,Credit,Balance\n" +
                                  "2026-08-01,Opening deposit,,,\"5,000.00\",15000\n" +
                                  "2026-08-02,Cheque,000123,2000,,13000\n");
            Assert.Equal(2, r.Lines.Count);
            Assert.Equal(5000m, r.Lines[0].Amount);
            Assert.Equal(-2000m, r.Lines[1].Amount);
            Assert.Equal("000123", r.Lines[1].Reference);
            Assert.Equal(10000m, r.OpeningBalance);
            Assert.Equal(13000m, r.ClosingBalance);
        }

        [Fact]
        public void Single_amount_column_and_slash_dates_work()
        {
            var r = _parser.Parse("Date,Narration,Amount\r\n05/08/2026,Fee,(25.50)\r\n06/08/2026,Interest,10\r\n");
            Assert.Equal(new DateTime(2026, 8, 5), r.Lines[0].Date);
            Assert.Equal(-25.50m, r.Lines[0].Amount);
            Assert.Equal(10m, r.Lines[1].Amount);
            Assert.Null(r.OpeningBalance);   // no balance column: the caller must supply it
        }

        [Fact]
        public void Inconsistent_balance_column_is_not_trusted()
        {
            var r = _parser.Parse("Date,Description,Amount,Balance\n2026-08-01,a,100,1100\n2026-08-02,b,50,9999\n");
            Assert.Null(r.OpeningBalance);
            Assert.Null(r.ClosingBalance);
        }

        [Theory]
        [InlineData("Description,Amount\nx,5")]                              // no date column
        [InlineData("Date,Description\n2026-08-01,x")]                       // no amount columns
        [InlineData("Date,Amount\nnot-a-date,5")]
        [InlineData("Date,Debit,Credit\n2026-08-01,5,5")]                    // both sides
        [InlineData("Date,Amount\n2026-08-01,0")]
        [InlineData("Date,Amount")]
        public void Bad_files_are_rejected_with_a_message(string csv) =>
            Assert.Throws<AccountingDomainException>(() => _parser.Parse(csv));

        [Fact]
        public void Parser_is_chosen_by_extension()
        {
            Assert.True(_parser.CanParse("june.CSV"));
            Assert.False(_parser.CanParse("june.xlsx"));
        }
    }

    public class BankEntityTests
    {
        private static readonly DateTime D = new(2026, 8, 10);
        private static readonly Account Root = Account.CreateRoot(null, "1", "Assets", AccountType.Asset);

        private static Account Leaf(bool bank)
        {
            var a = Account.CreateChild(Root, bank ? "101" : "102", "Acct", isGroup: false);
            a.SetFlags(bank, false, false, null);
            return a;
        }

        [Fact]
        public void Bank_account_needs_a_bank_ledger()
        {
            Assert.Throws<AccountingDomainException>(() => BankAccount.Create(null, Leaf(false), "DBBL", null, "123", "BDT", "a"));
            var b = BankAccount.Create(null, Leaf(true), " DBBL ", " Gulshan ", " 123 ", "bdt", "a");
            Assert.Equal("DBBL", b.BankName);
            Assert.Equal("BDT", b.CurrencyCode);
        }

        [Fact]
        public void Statement_must_add_up()
        {
            var lines = new (DateTime, string?, string?, decimal)[] { (D, "a", null, 100m), (D.AddDays(1), "b", null, -30m) };
            var s = BankStatement.Create(null, 1, "f.csv", 1000m, 1070m, lines, "a");
            Assert.Equal(D, s.FromDate);
            Assert.Equal(D.AddDays(1), s.ToDate);
            Assert.Equal(2, s.Lines.Count);
            Assert.Throws<AccountingDomainException>(() => BankStatement.Create(null, 1, "f.csv", 1000m, 1000m, lines, "a"));
            Assert.Throws<AccountingDomainException>(() => BankStatement.Create(null, 1, "f.csv", 0m, 0m, Array.Empty<(DateTime, string?, string?, decimal)>(), "a"));
        }

        [Fact]
        public void A_line_takes_one_adjustment_voucher()
        {
            var s = BankStatement.Create(null, 1, "f", 0m, -5m, new (DateTime, string?, string?, decimal)[] { (D, "fee", null, -5m) }, "a");
            s.Lines[0].LinkAdjustment(7);
            Assert.Throws<AccountingDomainException>(() => s.Lines[0].LinkAdjustment(8));
        }

        [Fact]
        public void Cheque_lifecycle()
        {
            var c = Cheque.Create(null, 1, ChequeDirection.Issued, " 000123 ", D.AddDays(10), 500m, "Supplier", null, null, "a");
            Assert.Equal("000123", c.ChequeNo);
            Assert.True(c.IsPostDated(D));
            Assert.False(c.IsPostDated(D.AddDays(10)));

            c.Clear(D.AddDays(11), "a");
            Assert.Equal(ChequeStatus.Cleared, c.Status);
            Assert.False(c.IsPostDated(D));
            Assert.Throws<AccountingDomainException>(() => c.Bounce(D, "x", "a"));   // cleared is final
        }

        [Fact]
        public void Bounce_needs_a_reason_and_can_then_be_cancelled()
        {
            var c = Cheque.Create(null, 1, ChequeDirection.Received, "9", D, 100m, null, null, null, "a");
            Assert.Throws<AccountingDomainException>(() => c.Bounce(D, " ", "a"));
            c.Bounce(D, "insufficient funds", "a");
            Assert.Equal(ChequeStatus.Bounced, c.Status);
            Assert.Contains("insufficient funds", c.Notes);
            Assert.Throws<AccountingDomainException>(() => c.Clear(D, "a"));
            c.Cancel(D, "a");
            Assert.Equal(ChequeStatus.Cancelled, c.Status);
        }

        [Theory]
        [InlineData("", 10)]
        [InlineData("1", 0)]
        [InlineData("1", -5)]
        public void Invalid_cheques_are_rejected(string no, decimal amount) =>
            Assert.Throws<AccountingDomainException>(() => Cheque.Create(null, 1, ChequeDirection.Issued, no, D, amount, null, null, null, "a"));

        [Fact]
        public void Match_rows_can_be_locked()
        {
            var g = Guid.NewGuid();
            var m = BankMatch.ForLine(null, 1, g, 5, false, "a");
            Assert.Null(m.ReconciliationId);
            m.Lock(3);
            Assert.Equal(3, m.ReconciliationId);
        }
    }
}
