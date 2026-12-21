using Erp.Core.Contracts.Hrm;
using Erp.Modules.HRM.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.HRM.Services
{
    public class EmployeeLookup : IEmployeeLookup
    {
        private readonly IHrmUnitOfWork _uow;
        public EmployeeLookup(IHrmUnitOfWork uow) => _uow = uow;

        private IQueryable<EmployeeLookupDto> Query() =>
            _uow.Employees.Query().AsNoTracking().Where(e => !e.IsDeleted)
                .Select(e => new EmployeeLookupDto(e.Id, e.EmployeeCode, e.FullName,
                    e.Designation != null ? e.Designation.Title : null, e.Department != null ? e.Department.Name : null, e.Phone, e.IsActive));

        public async Task<IReadOnlyList<EmployeeLookupDto>> ListAsync(bool activeOnly = true)
        {
            var q = Query();
            if (activeOnly) q = q.Where(e => e.IsActive);
            return await q.OrderBy(e => e.Name).ToListAsync();
        }

        public Task<EmployeeLookupDto?> GetAsync(int id) => Query().FirstOrDefaultAsync(e => e.Id == id);
    }
}
