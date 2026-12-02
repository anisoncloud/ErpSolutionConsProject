namespace Erp.Core.Contracts.Crm
{
    // CRM facts for other modules. Handlers run in-process after the CRM transaction has committed;
    // a failing handler is logged and never undoes the CRM change, so handlers must be idempotent and retryable.

    public interface ICrmIntegrationEvent
    {
        DateTime OccurredAt { get; }
    }

    public interface ICrmIntegrationEventHandler<in TEvent> where TEvent : ICrmIntegrationEvent
    {
        Task HandleAsync(TEvent integrationEvent, CancellationToken cancellationToken = default);
    }

    /// <summary>Details of a CRM company changed. A null field means unchanged.</summary>
    public record CompanyUpdatedIntegrationEvent(
        int CompanyId,
        string? Name,
        string? Address,
        string? Phone,
        string? Email,
        bool? IsActive,
        string? PrimaryContactName,
        string? PrimaryContactPhone,
        string? PrimaryContactEmail,
        DateTime OccurredAt) : ICrmIntegrationEvent;

    /// <summary>A CRM company was marked as a customer.</summary>
    public record CompanyWonIntegrationEvent(int CompanyId, DateTime OccurredAt) : ICrmIntegrationEvent;
}
