using Erp.Core.Contracts.Crm;

namespace Erp.Core.Contracts.Accounting
{
    public enum EnsurePartyOutcome
    {
        /// <summary>A new customer party was created.</summary>
        Created = 1,
        /// <summary>An existing manual party was linked to the CRM company by name.</summary>
        Linked = 2,
        /// <summary>A party was already linked to this CRM company; nothing changed.</summary>
        AlreadyExisted = 3,
        /// <summary>Several parties match by name; nothing was linked or created. <see cref="EnsureCustomerPartyResult.Message"/> explains.</summary>
        NeedsReview = 4
    }

    public record EnsureCustomerPartyResult(int? PartyId, EnsurePartyOutcome Outcome, string? Message = null);

    /// <summary>Creates, links and updates accounting customer parties from CRM companies.</summary>
    public interface ICustomerPartyService
    {
        /// <summary>Idempotent: finds by CRM id, then links a single name match, otherwise creates.</summary>
        Task<EnsureCustomerPartyResult> EnsureFromCrmAsync(int crmCompanyId, CancellationToken ct);
        Task<bool> ExistsForCrmCompanyAsync(int crmCompanyId, CancellationToken ct);
        /// <summary>Updates contact fields only; never credit limit, terms, TIN/BIN or the control account.</summary>
        Task ApplyCrmContactUpdateAsync(CrmCustomerDto dto, CancellationToken ct);
    }
}
