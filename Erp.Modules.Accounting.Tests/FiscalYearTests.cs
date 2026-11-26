using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Xunit;

namespace Erp.Modules.Accounting.Tests
{
    public class FiscalYearTests
    {
        [Fact]
        public void Create_builds_twelve_contiguous_monthly_periods()
        {
            var year = FiscalYear.Create(null, "FY 2026-27", new DateTime(2026, 7, 15));

            Assert.Equal(new DateTime(2026, 7, 1), year.StartDate);
            Assert.Equal(new DateTime(2027, 6, 30), year.EndDate);
            Assert.Equal(12, year.Periods.Count);

            var periods = year.Periods.OrderBy(p => p.PeriodNumber).ToList();
            Assert.Equal(Enumerable.Range(1, 12), periods.Select(p => p.PeriodNumber));
            Assert.Equal(year.StartDate, periods[0].StartDate);
            Assert.Equal(year.EndDate, periods[^1].EndDate);
            for (var i = 1; i < periods.Count; i++)
                Assert.Equal(periods[i - 1].EndDate.AddDays(1), periods[i].StartDate);
            Assert.All(periods, p => Assert.Equal(PeriodStatus.Open, p.Status));
        }

        [Fact]
        public void Leap_february_has_29_days()
        {
            var year = FiscalYear.Create(null, "FY", new DateTime(2027, 7, 1));
            var feb = year.Periods.Single(p => p.StartDate.Month == 2);
            Assert.Equal(new DateTime(2028, 2, 29), feb.EndDate);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        public void Name_is_required(string name)
        {
            Assert.Throws<AccountingDomainException>(() => FiscalYear.Create(null, name, DateTime.Today));
        }

        [Fact]
        public void Name_length_is_limited()
        {
            Assert.Throws<AccountingDomainException>(() => FiscalYear.Create(null, new string('x', 51), DateTime.Today));
        }

        [Fact]
        public void Overlaps_and_contains()
        {
            var year = FiscalYear.Create(null, "FY", new DateTime(2026, 1, 1));
            Assert.True(year.Overlaps(new DateTime(2026, 12, 31), new DateTime(2027, 6, 1)));
            Assert.False(year.Overlaps(new DateTime(2027, 1, 1), new DateTime(2027, 12, 31)));
            Assert.True(year.Contains(new DateTime(2026, 12, 31, 18, 0, 0)));
            Assert.False(year.Contains(new DateTime(2027, 1, 1)));
        }
    }

    public class FiscalPeriodTests
    {
        private static FiscalPeriod NewPeriod() =>
            FiscalYear.Create(null, "FY", new DateTime(2026, 1, 1)).Periods.First();

        [Fact]
        public void Posting_permission_by_status()
        {
            var p = NewPeriod();
            Assert.True(p.AllowsPosting(false));

            p.SoftClose("alice");
            Assert.False(p.AllowsPosting(false));
            Assert.True(p.AllowsPosting(true));

            p.HardLock("alice");
            Assert.False(p.AllowsPosting(true));
        }

        [Fact]
        public void Transitions_record_who_and_when()
        {
            var p = NewPeriod();
            p.SoftClose("alice");
            Assert.Equal(PeriodStatus.SoftClosed, p.Status);
            Assert.Equal("alice", p.StatusChangedBy);
            Assert.NotNull(p.StatusChangedAt);
        }

        [Fact]
        public void Invalid_transitions_throw()
        {
            var p = NewPeriod();
            Assert.Throws<AccountingDomainException>(() => p.Reopen("a", "why", false)); // already open
            p.SoftClose("a");
            Assert.Throws<AccountingDomainException>(() => p.SoftClose("a"));
            p.HardLock("a");
            Assert.Throws<AccountingDomainException>(() => p.HardLock("a"));
        }

        [Fact]
        public void Reopen_needs_reason_and_open_year()
        {
            var p = NewPeriod();
            p.HardLock("a");

            Assert.Throws<AccountingDomainException>(() => p.Reopen("a", " ", false));
            Assert.Throws<AccountingDomainException>(() => p.Reopen("a", "fix", yearClosed: true));

            p.Reopen("a", " late invoice ", false);
            Assert.Equal(PeriodStatus.Open, p.Status);
            Assert.Equal("late invoice", p.StatusReason);
        }

        [Fact]
        public void Contains_ignores_time_of_day()
        {
            var p = NewPeriod();
            Assert.True(p.Contains(new DateTime(2026, 1, 31, 23, 59, 0)));
            Assert.False(p.Contains(new DateTime(2026, 2, 1)));
        }
    }
}
