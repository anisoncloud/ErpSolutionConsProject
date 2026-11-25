using Erp.Core;

namespace Erp.Modules.Accounting.Entities
{
    public class FiscalYear : BaseEntity
    {
        public int? CompanyId { get; private set; }
        public string Name { get; private set; } = string.Empty;
        public DateTime StartDate { get; private set; }
        public DateTime EndDate { get; private set; }
        /// <summary>Set by the year-end closing process (a later phase).</summary>
        public bool IsClosed { get; private set; }
        public ICollection<FiscalPeriod> Periods { get; private set; } = new List<FiscalPeriod>();

        private FiscalYear() { }

        /// <summary>Creates a 12-month year starting on the first day of the given month, with monthly periods.</summary>
        public static FiscalYear Create(int? companyId, string name, DateTime startMonth)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 50)
                throw new AccountingDomainException("Fiscal year name is required (up to 50 characters).");

            var start = new DateTime(startMonth.Year, startMonth.Month, 1);
            var year = new FiscalYear
            {
                CompanyId = companyId, Name = name.Trim(), StartDate = start, EndDate = start.AddYears(1).AddDays(-1)
            };
            for (var i = 0; i < 12; i++)
            {
                var pStart = start.AddMonths(i);
                year.Periods.Add(FiscalPeriod.Create(year, i + 1, pStart.ToString("MMM yyyy"),
                    pStart, pStart.AddMonths(1).AddDays(-1)));
            }
            return year;
        }

        public bool Overlaps(DateTime start, DateTime end) => StartDate <= end && start <= EndDate;
        public bool Contains(DateTime date) => date.Date >= StartDate && date.Date <= EndDate;
    }
}
