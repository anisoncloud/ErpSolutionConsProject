using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.MappingDto;
using Erp.Modules.Accounting.Repositories;
using Erp.Modules.Accounting.Security;

namespace Erp.Modules.Accounting.Services
{
    public interface IFiscalYearService
    {
        Task<List<FiscalYearDto>> ListAsync();
        Task<FiscalYearDto?> GetAsync(int id);
        Task<int> CreateAsync(string name, DateTime startMonth);
        Task SoftCloseAsync(int periodId);
        Task HardLockAsync(int periodId);
        Task ReopenAsync(int periodId, string? reason);
    }

    public class FiscalYearService : IFiscalYearService
    {
        private const string Entity = "FiscalPeriod";
        private readonly IAccountingUnitOfWork _uow;
        private readonly IAccountingUserContext _user;
        private readonly IAuditService _audit;

        public FiscalYearService(IAccountingUnitOfWork uow, IAccountingUserContext user, IAuditService audit)
        {
            _uow = uow;
            _user = user;
            _audit = audit;
        }

        public async Task<List<FiscalYearDto>> ListAsync() =>
            (await _uow.FiscalYears.ListAsync(_user.CompanyId)).Select(y => new FiscalYearDto
            {
                Id = y.Id, Name = y.Name, StartDate = y.StartDate, EndDate = y.EndDate, IsClosed = y.IsClosed
            }).ToList();

        public async Task<FiscalYearDto?> GetAsync(int id) =>
            (await _uow.FiscalYears.GetWithPeriodsAsync(id, _user.CompanyId))?.ToDto();

        public async Task<int> CreateAsync(string name, DateTime startMonth)
        {
            var year = FiscalYear.Create(_user.CompanyId, name, startMonth);
            if (await _uow.FiscalYears.OverlapsAsync(_user.CompanyId, year.StartDate, year.EndDate))
                throw new AccountingDomainException("The fiscal year overlaps an existing fiscal year.");
            year.CreatedBy = _user.UserName;
            foreach (var p in year.Periods) p.CreatedBy = _user.UserName;

            await _uow.FiscalYears.AddAsync(year);
            await _uow.SaveChangesAsync(); // need the generated Id for the audit row
            await _audit.LogAsync("Create", "FiscalYear", year.Id, after: new { year.Name, year.StartDate, year.EndDate });
            await _uow.SaveChangesAsync();
            return year.Id;
        }

        public Task SoftCloseAsync(int periodId) =>
            ChangeAsync(periodId, "SoftClose", (p, user, _) => p.SoftClose(user), null);

        public Task HardLockAsync(int periodId) =>
            ChangeAsync(periodId, "HardLock", (p, user, _) => p.HardLock(user), null);

        public Task ReopenAsync(int periodId, string? reason)
        {
            if (!_user.HasPermission(AccountingPermissions.PeriodReopen))
                throw new AccountingDomainException("You do not have permission to reopen periods.");
            return ChangeAsync(periodId, "Reopen",
                (p, user, r) => p.Reopen(user, r, p.FiscalYear?.IsClosed ?? false), reason);
        }

        private async Task ChangeAsync(int periodId, string action, Action<FiscalPeriod, string?, string?> apply, string? reason)
        {
            var period = await _uow.FiscalPeriods.GetAsync(periodId, _user.CompanyId)
                         ?? throw new AccountingDomainException("Period not found.");
            var before = new { period.Status };
            apply(period, _user.UserName, reason);
            await _audit.LogAsync(action, Entity, period.Id, before, new { period.Status }, reason);
            await _uow.SaveChangesAsync();
        }
    }
}
