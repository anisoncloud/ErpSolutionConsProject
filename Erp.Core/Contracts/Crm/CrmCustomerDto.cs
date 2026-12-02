namespace Erp.Core.Contracts.Crm
{
    /// <summary>A CRM company as seen by other modules. <see cref="Id"/> is the CRM CompanyId.</summary>
    public record CrmCustomerDto(
        int Id,
        string Name,
        string? Address,
        string? Phone,
        string? Email,
        bool IsActive,
        string? PrimaryContactName = null,
        string? PrimaryContactPhone = null,
        string? PrimaryContactEmail = null);
}
