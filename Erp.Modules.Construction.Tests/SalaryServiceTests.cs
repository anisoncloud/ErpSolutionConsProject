using Erp.Core.Contracts.Hrm;
using Erp.Infrastructure.Data;
using Erp.Modules.Construction.DTOs;
using Erp.Modules.Construction.Entities;
using Erp.Modules.Construction.Enums;
using Erp.Modules.Construction.Security;
using Erp.Modules.Construction.Services;
using Xunit;

namespace Erp.Modules.Construction.Tests
{
    public class SalaryServiceTests : ServiceTestBase
    {
        private static readonly DateTime Today = DateTime.Today;
        private static readonly DateTime LastMonth = new DateTime(Today.Year, Today.Month, 1).AddMonths(-1);
        private static readonly DateTime TwoMonthsAgo = LastMonth.AddMonths(-1);
        private readonly FakeAccounting _accounting = new();
        private readonly FakeEmployees _employees = new();
        private readonly int _p1, _p2;

        public SalaryServiceTests()
        {
            using var db = Db();
            var p1 = Project.Create("P1", "Mirpur", null, null, null, null, 0, null, "t");
            var p2 = Project.Create("P2", "Uttara", null, null, null, null, 0, null, "t");
            db.AddRange(p1, p2);
            db.Add(new ConstructionSetting { SalaryAccount = "5-1-5", StaffAdvanceAccount = "1-1-9" });
            db.SaveChanges();
            (_p1, _p2) = (p1.Id, p2.Id);
            _employees.Add(new EmployeeLookupDto(10, "E-10", "Engineer Hasan", "Site engineer", "Projects", null, true));
            _employees.Add(new EmployeeLookupDto(11, "E-11", "Supervisor Rana", "Supervisor", "Projects", null, true));
        }

        private SalaryService Service(TestUser? user = null) => new(new UnitOfWork(Db()), user ?? As("site"), _accounting, _employees);

        private static SalaryLineDto Line(int? employee, string? name, decimal gross, decimal advance = 0, decimal other = 0) =>
            new() { EmployeeId = employee, Name = name, Gross = gross, AdvanceDeduction = advance, OtherDeduction = other };

        private SalarySheetEditDto Sheet(DateTime month, int? project = null, params SalaryLineDto[] lines) => new()
        {
            ProjectId = project ?? _p1, Year = month.Year, Month = month.Month, PaymentDate = Today, PaymentAccountCode = "CASH", Lines = lines.ToList()
        };

        private async Task<int> AdvanceAsync(int? employee, string? name, decimal amount, bool post = true)
        {
            var id = await Service().SaveAdvanceAsync(new StaffAdvanceDto { ProjectId = _p1, EmployeeId = employee, Name = name, Amount = amount, PaymentAccountCode = "CASH" });
            if (post) await Service().PostAdvanceAsync(id);
            return id;
        }

        [Fact]
        public async Task A_sheet_takes_HRM_people_and_people_known_by_name()
        {
            var id = await Service().SaveSheetAsync(Sheet(LastMonth, null, Line(10, null, 45000), Line(null, "Night guard Jalil", 12000, other: 400)));
            var s = (await Service().GetSheetAsync(id))!;
            Assert.Equal($"SAL-{Today.Year}-0001", s.Number);
            Assert.Equal(("Engineer Hasan", "Site engineer"), (s.Lines[0].Name, s.Lines[0].Designation));
            Assert.Equal((57000m, 400m, 56600m), (s.Gross, s.OtherDeducted, s.Net));
            Assert.Equal(LastMonth.ToString("MMMM yyyy"), s.Period);
        }

        [Fact]
        public async Task Posting_sends_the_salary_journal_with_advances_recovered()
        {
            await AdvanceAsync(null, "Night guard Jalil", 3000);
            var advanceJournal = Assert.Single(_accounting.Journals);
            Assert.Equal(("1-1-9", 3000m), (advanceJournal.Lines[0].AccountCode, advanceJournal.Lines[0].Debit));
            Assert.Equal(("CASH", 3000m), (advanceJournal.Lines[1].AccountCode, advanceJournal.Lines[1].Credit));

            var id = await Service().SaveSheetAsync(Sheet(LastMonth, null, Line(10, null, 45000), Line(null, "night guard jalil", 12000, advance: 2000, other: 500)));
            await Service().PostSheetAsync(id);

            var j = _accounting.Journals.Single(x => x.SourceKey == $"SAL:{id}");
            Assert.Equal(("5-1-5", 56500m, "P1"), (j.Lines[0].AccountCode, j.Lines[0].Debit, j.Lines[0].CostCenter));   // gross less other cuts
            Assert.Equal(("1-1-9", 2000m), (j.Lines[1].AccountCode, j.Lines[1].Credit));
            Assert.Equal(("CASH", 54500m), (j.Lines[2].AccountCode, j.Lines[2].Credit));
            Assert.Equal(j.Lines.Sum(l => l.Debit), j.Lines.Sum(l => l.Credit));

            var owed = Assert.Single(await Service().AdvanceBalancesAsync());
            Assert.Equal((3000m, 2000m, 1000m), (owed.Given, owed.Deducted, owed.Outstanding));   // names match case-insensitively
        }

        [Fact]
        public async Task Advance_cuts_cannot_exceed_what_is_owed()
        {
            await AdvanceAsync(11, null, 1000);
            await AdvanceAsync(11, null, 500, post: false);   // a draft is not owed yet
            var id = await Service().SaveSheetAsync(Sheet(LastMonth, null, Line(11, null, 20000, advance: 1500)));
            await Refused(() => Service().PostSheetAsync(id), "more than the advance still owed (1,000.00)");
            Assert.Empty(_accounting.Journals.Where(j => j.SourceKey.StartsWith("SAL:")));
        }

        [Fact]
        public async Task A_new_sheet_copies_the_latest_earlier_month()
        {
            var first = await Service().SaveSheetAsync(Sheet(TwoMonthsAgo, null, Line(10, null, 45000, other: 1000), Line(null, "Guard Jalil", 12000)));
            await Service().PostSheetAsync(first);
            await AdvanceAsync(null, "Guard Jalil", 2500);

            var next = await Service().NewSheetAsync(_p1, LastMonth.Year, LastMonth.Month);
            Assert.StartsWith(Service().GetSheetAsync(first).Result!.Number, next.CopiedFrom);
            Assert.Equal(new[] { "Engineer Hasan", "Guard Jalil" }, next.Lines.Select(l => l.Name));
            Assert.Equal(new[] { 45000m, 12000m }, next.Lines.Select(l => l.Gross));
            Assert.All(next.Lines, l => Assert.Equal(0m, l.OtherDeduction));   // deductions are entered each month
            Assert.Equal(2500m, next.Lines[1].AdvanceOutstanding);
            Assert.Equal("CASH", next.PaymentAccountCode);
            Assert.Empty((await Service().NewSheetAsync(_p2, LastMonth.Year, LastMonth.Month)).Lines);   // other project: nothing to copy
        }

        [Fact]
        public async Task A_new_sheet_fills_in_advances_and_adds_people_who_owe_one()
        {
            var first = await Service().SaveSheetAsync(Sheet(TwoMonthsAgo, null, Line(10, null, 45000), Line(null, "Guard Jalil", 2000)));
            await Service().PostSheetAsync(first);
            await AdvanceAsync(null, "Guard Jalil", 2500);      // more than his salary
            await AdvanceAsync(null, "Mason Kader", 1200);      // not on the last sheet
            await AdvanceAsync(null, "Helper Rina", 300, post: false);   // a draft does not count

            var next = await Service().NewSheetAsync(_p1, DateTime.Today.Year, DateTime.Today.Month);
            Assert.Equal(new[] { "Engineer Hasan", "Guard Jalil", "Mason Kader" }, next.Lines.Select(l => l.Name));
            Assert.Equal(new[] { 0m, 2000m, 1200m }, next.Lines.Select(l => l.AdvanceDeduction));   // cut up to the salary
            Assert.Equal(new[] { 45000m, 0m, -1200m }, next.Lines.Select(l => l.Net));
            Assert.Equal(new[] { false, false, true }, next.Lines.Select(l => l.AddedForAdvance));
            Assert.Equal(new[] { 0m, 2500m, 1200m }, next.Lines.Select(l => l.AdvanceTakenInMonth));

            var none = await Service().NewSheetAsync(_p2, DateTime.Today.Year, DateTime.Today.Month);
            Assert.Empty(none.Lines);   // advances on another project are not added
        }

        [Fact]
        public async Task One_sheet_per_project_and_month()
        {
            var id = await Service().SaveSheetAsync(Sheet(LastMonth, null, Line(10, null, 1000)));
            await Refused(() => Service().SaveSheetAsync(Sheet(LastMonth, null, Line(11, null, 1000))), "already has a salary sheet");
            await Service().SaveSheetAsync(Sheet(LastMonth, _p2, Line(11, null, 1000)));   // another project is fine
            await Service().CancelSheetAsync(id, "Started again");
            await Service().SaveSheetAsync(Sheet(LastMonth, null, Line(11, null, 1000)));   // a cancelled one does not count
        }

        [Fact]
        public async Task Bad_lines_are_refused()
        {
            await Refused(() => Service().SaveSheetAsync(Sheet(LastMonth)), "at least one");
            await Refused(() => Service().SaveSheetAsync(Sheet(LastMonth, null, Line(10, null, 1000), Line(10, null, 1000))), "twice");
            await Refused(() => Service().SaveSheetAsync(Sheet(LastMonth, null, Line(null, "A", 1000), Line(null, "a ", 900))), "twice");
            await Refused(() => Service().SaveSheetAsync(Sheet(LastMonth, null, Line(null, "A", 1000, advance: 600, other: 500))), "more than the salary");
            await Refused(() => Service().SaveSheetAsync(Sheet(LastMonth, null, Line(null, "A", 0, other: 1))), "enter the salary");
            await Refused(() => Service().SaveSheetAsync(Sheet(LastMonth, null, Line(99, null, 1000))), "not found in HRM");
            await Refused(() => Service().SaveSheetAsync(Sheet(LastMonth, null, Line(null, null, 1000))), "name");
            var early = Sheet(LastMonth, null, Line(10, null, 1000));
            early.PaymentDate = LastMonth.AddDays(-1);
            await Refused(() => Service().SaveSheetAsync(early), "in that month or later");
            var cash = Sheet(LastMonth, null, Line(10, null, 1000));
            cash.PaymentAccountCode = "5-1-5";
            await Refused(() => Service().SaveSheetAsync(cash), "cash or bank");
        }

        [Fact]
        public async Task A_reversed_sheet_gives_back_the_advance_and_an_advance_already_cut_stays()
        {
            var adv = await AdvanceAsync(10, null, 5000);
            var sheet = await Service().SaveSheetAsync(Sheet(LastMonth, null, Line(10, null, 45000, advance: 5000)));
            await Service().PostSheetAsync(sheet);
            _accounting.SetStatus($"ADV:{adv}", "Reversed");
            await Refused(() => Service().ReverseAdvanceAsync(adv, "Given by mistake"), "already deducted");

            await Refused(() => Service().ReverseSheetAsync(sheet, "Wrong month"), "Delete it in Accounting first");   // its voucher is a draft there
            _accounting.SetStatus($"SAL:{sheet}", "Reversed");
            await Service().ReverseSheetAsync(sheet, "Wrong month");
            Assert.Equal(5000m, Assert.Single(await Service().AdvanceBalancesAsync()).Outstanding);
            await Service().ReverseAdvanceAsync(adv, "Given by mistake");
            Assert.Empty(await Service().AdvanceBalancesAsync());   // nothing posted left for this person
        }

        [Fact]
        public async Task Posting_needs_the_settings_and_the_permission()
        {
            var id = await Service().SaveSheetAsync(Sheet(LastMonth, null, Line(10, null, 1000)));
            await Refused(() => Service(As("clerk", ConstructionPermissions.SalaryPost)).PostSheetAsync(id), "permission");
            await Refused(() => Service(As("guard", ConstructionPermissions.SalaryManage)).SaveAdvanceAsync(new StaffAdvanceDto { ProjectId = _p1, Name = "X", Amount = 1, PaymentAccountCode = "CASH" }), "permission");
            using (var db = Db())
            {
                db.Set<ConstructionSetting>().Single().SalaryAccount = null;
                db.SaveChanges();
            }
            await Refused(() => Service().PostSheetAsync(id), "Construction settings");
            Assert.Equal(SalarySheetStatus.Draft, (await Service().GetSheetAsync(id))!.Status);
            await AdvanceAsync(null, "Guard", 100);   // an advance needs only the advance account
        }

        [Fact]
        public async Task Lists_filter()
        {
            await Service().SaveSheetAsync(Sheet(LastMonth, null, Line(10, null, 1000)));
            await Service().SaveSheetAsync(Sheet(LastMonth, _p2, Line(10, null, 2000)));
            Assert.Equal(2000m, Assert.Single(await Service().ListSheetsAsync(_p2)).Gross);
            Assert.Equal(2, (await Service().ListSheetsAsync(year: LastMonth.Year, status: SalarySheetStatus.Draft)).Count);
            await AdvanceAsync(null, "Guard Jalil", 100);
            Assert.Single(await Service().ListAdvancesAsync(term: "Jalil"));
            Assert.Empty(await Service().ListAdvancesAsync(_p2));
        }

        private class FakeEmployees : IEmployeeLookup
        {
            private readonly List<EmployeeLookupDto> _all = new();
            public void Add(EmployeeLookupDto e) => _all.Add(e);
            public Task<IReadOnlyList<EmployeeLookupDto>> ListAsync(bool activeOnly = true) =>
                Task.FromResult<IReadOnlyList<EmployeeLookupDto>>(_all.Where(e => !activeOnly || e.IsActive).ToList());
            public Task<EmployeeLookupDto?> GetAsync(int id) => Task.FromResult(_all.FirstOrDefault(e => e.Id == id));
        }
    }
}
