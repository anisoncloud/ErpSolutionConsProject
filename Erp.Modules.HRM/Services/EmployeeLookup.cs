using Erp.Core.Contracts.Hrm;
using Erp.Modules.HRM.Entities;
using Erp.Modules.HRM.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.HRM.Services
{
    public class EmployeeLookup : IEmployeeLookup
    {
        private readonly IHrmUnitOfWork _uow;
        public EmployeeLookup(IHrmUnitOfWork uow) => _uow = uow;

        private IQueryable<Employee> Employees() => _uow.Employees.Query().AsNoTracking().Where(e => !e.IsDeleted);

        // Filter and sort on the entity, and build the DTO last: SQL Server cannot translate a filter or sort on a member of a
        // record made by its constructor.
        private static IQueryable<EmployeeLookupDto> Project(IQueryable<Employee> q) =>
            q.Select(e => new EmployeeLookupDto(e.Id, e.EmployeeCode, e.FullName,
                e.Designation != null ? e.Designation.Title : null, e.Department != null ? e.Department.Name : null, e.Phone, e.IsActive));

        public async Task<IReadOnlyList<EmployeeLookupDto>> ListAsync(bool activeOnly = true)
        {
            var q = Employees();
            if (activeOnly) q = q.Where(e => e.IsActive);
            return await Project(q.OrderBy(e => e.FullName)).ToListAsync();
        }

        public Task<EmployeeLookupDto?> GetAsync(int id) => Project(Employees().Where(e => e.Id == id)).FirstOrDefaultAsync();
    }
}
