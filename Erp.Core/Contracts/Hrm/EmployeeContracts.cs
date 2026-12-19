namespace Erp.Core.Contracts.Hrm
{
    public record EmployeeLookupDto(int Id, string Code, string Name, string? Designation, string? Department, string? Phone, bool IsActive);

    /// <summary>HRM employees as other modules see them (e.g. Construction's salary sheet). Implemented in HRM.</summary>
    public interface IEmployeeLookup
    {
        Task<IReadOnlyList<EmployeeLookupDto>> ListAsync(bool activeOnly = true);
        Task<EmployeeLookupDto?> GetAsync(int id);
    }
}
