namespace Erp.Core.Contracts.Crm
{
    /// <summary>
    /// Read-only access to CRM companies that are customers. Optional for other modules: when CRM is not installed
    /// this service is not registered, so consumers must resolve it as optional and fall back to manual entry.
    /// </summary>
    public interface ICrmCustomerQuery
    {
        Task<CrmCustomerDto?> GetByIdAsync(int companyId, CancellationToken ct);
        Task<IReadOnlyList<CrmCustomerDto>> SearchAsync(string? term, int take, CancellationToken ct);
        Task<IReadOnlyList<CrmCustomerDto>> GetByIdsAsync(IEnumerable<int> ids, CancellationToken ct);
        /// <summary>Every company marked as a customer, for the catch-up sync.</summary>
        Task<IReadOnlyList<CrmCustomerDto>> ListCustomersAsync(CancellationToken ct);
    }
}
