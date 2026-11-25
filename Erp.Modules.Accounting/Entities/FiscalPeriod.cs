using Erp.Core;
using Erp.Modules.Accounting.Enums;

namespace Erp.Modules.Accounting.Entities
{
    public class FiscalPeriod : BaseEntity
    {
        public int? CompanyId { get; private set; }
        public int FiscalYearId { get; private set; }
        public FiscalYear? FiscalYear { get; private set; }
        public int PeriodNumber { get; private set; }
        public string Name { get; private set; } = string.Empty;
        public DateTime StartDate { get; private set; }
        public DateTime EndDate { get; private set; }
        public PeriodStatus Status { get; private set; } = PeriodStatus.Open;
        public DateTime? StatusChangedAt { get; private set; }
        public string? StatusChangedBy { get; private set; }
        public string? StatusReason { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

        private FiscalPeriod() { }

        internal static FiscalPeriod Create(FiscalYear year, int number, string name, DateTime start, DateTime end) =>
            new() { FiscalYear = year, CompanyId = year.CompanyId, PeriodNumber = number, Name = name, StartDate = start, EndDate = end };

        public bool Contains(DateTime date) => date.Date >= StartDate && date.Date <= EndDate;

        /// <summary>Open: anyone with post rights. Soft-closed: privileged users only. Hard-locked: nobody.</summary>
        public bool AllowsPosting(bool userIsPrivileged) => Status switch
        {
            PeriodStatus.Open => true,
            PeriodStatus.SoftClosed => userIsPrivileged,
            _ => false
        };

        public void SoftClose(string? user)
        {
            if (Status != PeriodStatus.Open)
                throw new AccountingDomainException($"Only an open period can be soft-closed (current: {Status}).");
            Change(PeriodStatus.SoftClosed, user, null);
        }

        public void HardLock(string? user)
        {
            if (Status == PeriodStatus.HardLocked)
                throw new AccountingDomainException("The period is already hard-locked.");
            Change(PeriodStatus.HardLocked, user, null);
        }

        public void Reopen(string? user, string? reason, bool yearClosed)
        {
            if (Status == PeriodStatus.Open) throw new AccountingDomainException("The period is already open.");
            if (yearClosed) throw new AccountingDomainException("The fiscal year is closed; its periods cannot be reopened.");
            if (string.IsNullOrWhiteSpace(reason)) throw new AccountingDomainException("A reason is required to reopen a period.");
            Change(PeriodStatus.Open, user, reason.Trim());
        }

        private void Change(PeriodStatus status, string? user, string? reason)
        {
            Status = status;
            StatusChangedAt = DateTime.UtcNow;
            StatusChangedBy = user;
            StatusReason = reason;
            UpdatedAt = DateTime.UtcNow;
            UpdatedBy = user;
        }
    }
}
