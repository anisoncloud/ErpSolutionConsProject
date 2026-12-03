using Erp.Core.Contracts.Accounting;
using Erp.Core.Contracts.Crm;
using Erp.Core.StaticClasses;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Modules.Accounting.Services
{
    /// <summary>Settings for customers that come from CRM. Bound from the "Accounting" configuration section.</summary>
    public class AccountingOptions
    {
        /// <summary>Code of the receivable control account every CRM customer posts to. Required for creating customers from CRM.</summary>
        public string? DefaultReceivableControlAccountCode { get; set; }
        public int DefaultCustomerPaymentTermsDays { get; set; } = 30;
        /// <summary>
        /// Code of the payable control account suppliers created from purchase orders post to. Optional when the chart has exactly
        /// one active payable control account (that one is used).
        /// </summary>
        public string? DefaultPayableControlAccountCode { get; set; }
    }

    public record CrmCompanyChoiceDto(CrmCustomerDto Company, int? PartyId);

    public record CrmSyncSummary(int Created, int Linked, int Updated, int NeedsReview, int Failed, IReadOnlyList<string> Messages);

    /// <summary>What the Accounting screens use to offer CRM customers. Everything here is a no-op when CRM is not installed.</summary>
    public interface ICrmPartyImportService
    {
        bool IsCrmAvailable { get; }
        Task<List<CrmCompanyChoiceDto>> SearchAsync(string? term, CancellationToken ct = default);
        /// <summary>Catch-up: ensures a customer party for every CRM customer and refreshes the contact details of linked ones.</summary>
        Task<CrmSyncSummary> SyncAllAsync(CancellationToken ct = default);
    }

    /// <summary>Decides what to do with a CRM company, given the customers Accounting already has. No I/O, so it can be tested.</summary>
    public static class CustomerPartyMatcher
    {
        public record Decision(EnsurePartyOutcome Outcome, Party? Party, string? Message);

        public static Decision Decide(CrmCustomerDto crm, IReadOnlyList<Party> customers)
        {
            var linked = customers.FirstOrDefault(p => p.CrmCompanyId == crm.Id);
            if (linked is not null) return new Decision(EnsurePartyOutcome.AlreadyExisted, linked, null);

            var key = NameNormalizer.Normalize(crm.Name);
            var byName = key.Length == 0
                ? new List<Party>()
                : customers.Where(p => p.CrmCompanyId is null && NameNormalizer.Normalize(p.Name) == key).ToList();
            return byName.Count switch
            {
                0 => new Decision(EnsurePartyOutcome.Created, null, null),
                1 => new Decision(EnsurePartyOutcome.Linked, byName[0], null),
                _ => new Decision(EnsurePartyOutcome.NeedsReview, null,
                    $"'{crm.Name}' matches {byName.Count} customers by name ({string.Join(", ", byName.Select(p => p.Code))}). Link one by hand.")
            };
        }
    }

    public class CustomerPartyService : ICustomerPartyService, ICrmPartyImportService
    {
        private const string Entity = "Party";
        private readonly IAccountingUnitOfWork _uow;
        private readonly IAccountingUserContext _user;
        private readonly IAuditService _audit;
        private readonly IServiceProvider _services;
        private readonly AccountingOptions _options;
        private readonly ILogger<CustomerPartyService> _log;

        public CustomerPartyService(IAccountingUnitOfWork uow, IAccountingUserContext user, IAuditService audit,
            IServiceProvider services, AccountingOptions options, ILogger<CustomerPartyService> log)
        {
            _uow = uow;
            _user = user;
            _audit = audit;
            _services = services;
            _options = options;
            _log = log;
        }

        // CRM is optional: the query exists only when the CRM module registered it.
        private ICrmCustomerQuery? Crm => _services.GetService<ICrmCustomerQuery>();

        public bool IsCrmAvailable => Crm is not null;

        public async Task<bool> ExistsForCrmCompanyAsync(int crmCompanyId, CancellationToken ct) =>
            (await _uow.Parties.ListAsync(_user.CompanyId, PartyKind.Customer)).Any(p => p.CrmCompanyId == crmCompanyId);

        public async Task<EnsureCustomerPartyResult> EnsureFromCrmAsync(int crmCompanyId, CancellationToken ct)
        {
            var crm = Crm ?? throw new AccountingDomainException("The CRM module is not available.");
            var company = await crm.GetByIdAsync(crmCompanyId, ct) ?? throw new AccountingDomainException("The CRM company was not found.");
            return await EnsureAsync(company);
        }

        private async Task<EnsureCustomerPartyResult> EnsureAsync(CrmCustomerDto company)
        {
            var customers = await _uow.Parties.ListAsync(_user.CompanyId, PartyKind.Customer);
            var decision = CustomerPartyMatcher.Decide(company, customers);
            switch (decision.Outcome)
            {
                case EnsurePartyOutcome.AlreadyExisted:
                    return new EnsureCustomerPartyResult(decision.Party!.Id, EnsurePartyOutcome.AlreadyExisted);

                case EnsurePartyOutcome.NeedsReview:
                    _log.LogWarning("CRM company {CompanyId}: {Message}", company.Id, decision.Message);
                    return new EnsureCustomerPartyResult(null, EnsurePartyOutcome.NeedsReview, decision.Message);

                case EnsurePartyOutcome.Linked:
                {
                    var party = decision.Party!;
                    var before = Snapshot(party);
                    party.LinkCrm(company.Id, _user.UserName);
                    party.ApplyCrmContact(company.Name, company.PrimaryContactName, ContactPhone(company), ContactEmail(company), company.Address, _user.UserName);
                    await _audit.LogAsync("CrmLink", Entity, party.Id, before, Snapshot(party));
                    await _uow.SaveChangesAsync();
                    return new EnsureCustomerPartyResult(party.Id, EnsurePartyOutcome.Linked);
                }

                default:
                    return await CreateAsync(company, customers);
            }
        }

        private async Task<EnsureCustomerPartyResult> CreateAsync(CrmCustomerDto company, IReadOnlyList<Party> customers)
        {
            var controlCode = _options.DefaultReceivableControlAccountCode?.Trim();
            if (string.IsNullOrEmpty(controlCode))
                throw new AccountingDomainException("No default receivable account is configured. Set Accounting:DefaultReceivableControlAccountCode to the code of a receivable control account.");
            var control = (await _uow.Accounts.ListAsync(_user.CompanyId)).FirstOrDefault(a => a.Code == controlCode)
                          ?? throw new AccountingDomainException($"The default receivable account '{controlCode}' does not exist.");

            var code = $"CUS-{company.Id:D5}";
            for (var n = 2; await _uow.Parties.CodeExistsAsync(_user.CompanyId, PartyKind.Customer, code); n++)
                code = $"CUS-{company.Id:D5}-{n}";

            // Domain rules validate everything (control account kind, lengths) before anything is added.
            var party = Party.Create(_user.CompanyId, PartyKind.Customer, code, company.Name, control, _user.UserName);
            party.Update(code, company.Name, control, company.PrimaryContactName, ContactPhone(company), ContactEmail(company), company.Address,
                tin: null, bin: null, creditLimit: 0, _options.DefaultCustomerPaymentTermsDays, _user.UserName, hasDocuments: false);
            party.LinkCrm(company.Id, _user.UserName);
            if (!company.IsActive) party.SetActive(false, _user.UserName);

            await _uow.Parties.AddAsync(party);
            await _uow.SaveChangesAsync();
            await _audit.LogAsync("CrmCreate", Entity, party.Id, after: Snapshot(party));
            await _uow.SaveChangesAsync();
            return new EnsureCustomerPartyResult(party.Id, EnsurePartyOutcome.Created);
        }

        public async Task ApplyCrmContactUpdateAsync(CrmCustomerDto dto, CancellationToken ct)
        {
            var party = (await _uow.Parties.ListAsync(_user.CompanyId, PartyKind.Customer)).FirstOrDefault(p => p.CrmCompanyId == dto.Id);
            if (party is null) return;
            var before = Snapshot(party);
            var changed = party.ApplyCrmContact(dto.Name, dto.PrimaryContactName, ContactPhone(dto), ContactEmail(dto), dto.Address, _user.UserName);
            // CRM can deactivate a customer. It never reactivates one: that stays an Accounting decision.
            if (!dto.IsActive && party.IsActive) { party.SetActive(false, _user.UserName); changed = true; }
            if (!changed) return;
            await _audit.LogAsync("CrmUpdate", Entity, party.Id, before, Snapshot(party));
            await _uow.SaveChangesAsync();
        }

        public async Task<List<CrmCompanyChoiceDto>> SearchAsync(string? term, CancellationToken ct = default)
        {
            var crm = Crm;
            if (crm is null) return new List<CrmCompanyChoiceDto>();
            var found = await crm.SearchAsync(term, 50, ct);
            var linked = (await _uow.Parties.ListAsync(_user.CompanyId, PartyKind.Customer))
                .Where(p => p.CrmCompanyId is not null).ToDictionary(p => p.CrmCompanyId!.Value, p => p.Id);
            return found.Select(c => new CrmCompanyChoiceDto(c, linked.TryGetValue(c.Id, out var id) ? id : null)).ToList();
        }

        public async Task<CrmSyncSummary> SyncAllAsync(CancellationToken ct = default)
        {
            var crm = Crm ?? throw new AccountingDomainException("The CRM module is not available.");
            int created = 0, linked = 0, updated = 0, review = 0, failed = 0;
            var messages = new List<string>();
            foreach (var company in await crm.ListCustomersAsync(ct))
            {
                try
                {
                    var result = await EnsureAsync(company);
                    switch (result.Outcome)
                    {
                        case EnsurePartyOutcome.Created: created++; break;
                        case EnsurePartyOutcome.Linked: linked++; break;
                        case EnsurePartyOutcome.NeedsReview: review++; messages.Add(result.Message!); break;
                        default: await ApplyCrmContactUpdateAsync(company, ct); updated++; break;
                    }
                }
                catch (AccountingDomainException ex)
                {
                    failed++;
                    messages.Add($"'{company.Name}': {ex.Message}");
                }
            }
            return new CrmSyncSummary(created, linked, updated, review, failed, messages);
        }

        // CRM keeps the company phone/email, and the primary contact's own as a fallback.
        private static string? ContactPhone(CrmCustomerDto c) => string.IsNullOrWhiteSpace(c.Phone) ? c.PrimaryContactPhone : c.Phone;
        private static string? ContactEmail(CrmCustomerDto c) => string.IsNullOrWhiteSpace(c.Email) ? c.PrimaryContactEmail : c.Email;

        private static object Snapshot(Party p) => new { p.Kind, p.Code, p.Name, p.CrmCompanyId, p.Phone, p.Email, p.Address, p.ContactPerson, p.IsActive };
    }

    /// <summary>A CRM company was marked as a customer: make sure Accounting has a customer party for it.</summary>
    public class CompanyWonHandler : ICrmIntegrationEventHandler<CompanyWonIntegrationEvent>
    {
        private readonly ICustomerPartyService _parties;
        public CompanyWonHandler(ICustomerPartyService parties) => _parties = parties;

        public Task HandleAsync(CompanyWonIntegrationEvent integrationEvent, CancellationToken cancellationToken = default) =>
            _parties.EnsureFromCrmAsync(integrationEvent.CompanyId, cancellationToken);
    }

    /// <summary>A CRM company changed: refresh the contact details of its customer party, if it has one.</summary>
    public class CompanyUpdatedHandler : ICrmIntegrationEventHandler<CompanyUpdatedIntegrationEvent>
    {
        private readonly ICustomerPartyService _parties;
        private readonly IServiceProvider _services;

        public CompanyUpdatedHandler(ICustomerPartyService parties, IServiceProvider services)
        {
            _parties = parties;
            _services = services;
        }

        public async Task HandleAsync(CompanyUpdatedIntegrationEvent integrationEvent, CancellationToken cancellationToken = default)
        {
            // The event says what changed; the party takes the full current state so a retry or a missed event cannot leave it half-updated.
            if (!await _parties.ExistsForCrmCompanyAsync(integrationEvent.CompanyId, cancellationToken)) return;
            var crm = _services.GetService<ICrmCustomerQuery>();
            var company = crm is null ? null : await crm.GetByIdAsync(integrationEvent.CompanyId, cancellationToken);
            if (company is not null) await _parties.ApplyCrmContactUpdateAsync(company, cancellationToken);
        }
    }
}
