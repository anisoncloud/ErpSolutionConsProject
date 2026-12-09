using Erp.Core.Contracts.Accounting;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Repositories;

namespace Erp.Modules.Accounting.Services
{
    /// <summary>
    /// Accounting's side of <see cref="ISalesCustomerPartyService"/>: a Sales directory customer becomes an Accounting customer when we
    /// first sell to it on credit. This follows from a sales document, so it needs no Accounting permission of the person selling.
    /// </summary>
    public class SalesCustomerPartyService : ISalesCustomerPartyService
    {
        private const string Entity = "Party";
        private readonly IAccountingUnitOfWork _uow;
        private readonly IAccountingUserContext _user;
        private readonly IAuditService _audit;
        private readonly AccountingOptions _options;

        public SalesCustomerPartyService(IAccountingUnitOfWork uow, IAccountingUserContext user, IAuditService audit, AccountingOptions? options = null)
        {
            _uow = uow;
            _user = user;
            _audit = audit;
            _options = options ?? new AccountingOptions();
        }

        public async Task<int> EnsureAsync(SalesCustomerPartyRequest request, CancellationToken ct = default)
        {
            try
            {
                var customers = await _uow.Parties.ListAsync(_user.CompanyId, PartyKind.Customer);
                var linked = customers.FirstOrDefault(p => p.SalesCustomerId == request.SourceCustomerId);
                if (linked is not null) return linked.Id;

                // CRM may already have made a party for this company (when it was marked won): use that one.
                if (request.CrmCompanyId is int crmId && customers.FirstOrDefault(p => p.CrmCompanyId == crmId) is { } fromCrm)
                {
                    if (fromCrm.SalesCustomerId is not null)
                        throw new AccountingDomainException($"The Accounting customer {fromCrm.Code} of this CRM company belongs to another sales customer.");
                    var before = Snapshot(fromCrm);
                    fromCrm.LinkSalesCustomer(request.SourceCustomerId, _user.UserName);
                    await _audit.LogAsync("SalesLink", Entity, fromCrm.Id, before, Snapshot(fromCrm));
                    await _uow.SaveChangesAsync();
                    return fromCrm.Id;
                }

                var control = await ReceivableControlAccountAsync();
                var code = (request.Code ?? string.Empty).Trim().ToUpperInvariant();
                if (code.Length == 0 || code.Length > 17) code = $"CUS-{request.SourceCustomerId:D5}";
                var candidate = code;
                for (var n = 2; await _uow.Parties.CodeExistsAsync(_user.CompanyId, PartyKind.Customer, candidate); n++)
                    candidate = $"{code}-{n}";

                // Domain rules validate everything (control account kind, lengths) before anything is added.
                var party = Party.Create(_user.CompanyId, PartyKind.Customer, candidate, request.Name, control, _user.UserName);
                party.Update(candidate, request.Name, control, request.ContactPerson, request.Phone, request.Email, request.Address,
                    request.Tin, request.Bin, request.CreditLimit, request.PaymentTermsDays, _user.UserName, hasDocuments: false);
                party.LinkSalesCustomer(request.SourceCustomerId, _user.UserName);
                if (request.CrmCompanyId is int crm) party.LinkCrm(crm, _user.UserName);
                if (!request.IsActive) party.SetActive(false, _user.UserName);

                await _uow.Parties.AddAsync(party);
                await _uow.SaveChangesAsync();
                await _audit.LogAsync("SalesCreate", Entity, party.Id, after: Snapshot(party));
                await _uow.SaveChangesAsync();
                return party.Id;
            }
            catch (AccountingDomainException ex) { throw new AccountingRejectedException(ex.Message); }
        }

        public async Task LinkAsync(int partyId, int sourceCustomerId, CancellationToken ct = default)
        {
            try
            {
                var party = await _uow.Parties.GetAsync(partyId, _user.CompanyId) ?? throw new AccountingDomainException("The customer was not found in Accounting.");
                if (party.Kind != PartyKind.Customer) throw new AccountingDomainException("This party is not a customer.");
                if (party.SalesCustomerId == sourceCustomerId) return;
                var before = Snapshot(party);
                party.LinkSalesCustomer(sourceCustomerId, _user.UserName);
                await _audit.LogAsync("SalesLink", Entity, party.Id, before, Snapshot(party));
                await _uow.SaveChangesAsync();
            }
            catch (AccountingDomainException ex) { throw new AccountingRejectedException(ex.Message); }
        }

        public async Task UpdateContactAsync(int partyId, SalesCustomerPartyRequest request, CancellationToken ct = default)
        {
            try
            {
                var party = await _uow.Parties.GetAsync(partyId, _user.CompanyId);
                if (party is null || party.Kind != PartyKind.Customer || party.SalesCustomerId != request.SourceCustomerId) return;
                var before = Snapshot(party);
                if (!party.ApplyContact(request.Name, request.ContactPerson, request.Phone, request.Email, request.Address, _user.UserName)) return;
                await _audit.LogAsync("SalesUpdate", Entity, party.Id, before, Snapshot(party));
                await _uow.SaveChangesAsync();
            }
            catch (AccountingDomainException ex) { throw new AccountingRejectedException(ex.Message); }
        }

        public async Task<IReadOnlyList<CustomerPartyDto>> ListCustomersAsync(CancellationToken ct = default) =>
            (await _uow.Parties.ListAsync(_user.CompanyId, PartyKind.Customer))
                .Select(p => new CustomerPartyDto(p.Id, p.Code, p.Name, p.ContactPerson, p.Phone, p.Email, p.Address, p.Tin, p.Bin,
                    p.CreditLimit, p.PaymentTermsDays, p.IsActive, p.CrmCompanyId, p.SalesCustomerId))
                .ToList();

        /// <summary>The configured receivable control account, or the only active one the chart has.</summary>
        private async Task<Account> ReceivableControlAccountAsync()
        {
            var accounts = await _uow.Accounts.ListAsync(_user.CompanyId);
            var configured = _options.DefaultReceivableControlAccountCode?.Trim();
            if (!string.IsNullOrEmpty(configured))
                return accounts.FirstOrDefault(a => a.Code == configured)
                       ?? throw new AccountingDomainException($"The default receivable account '{configured}' does not exist.");

            var receivables = accounts.Where(a => a.IsControlAccount && !a.IsGroup && a.IsActive && a.AccountType == AccountType.Asset).ToList();
            return receivables.Count switch
            {
                1 => receivables[0],
                0 => throw new AccountingDomainException(
                    "Accounting has no receivable control account for customers. Create an asset account marked as a control account (e.g. Accounts Receivable)."),
                _ => throw new AccountingDomainException(
                    $"Accounting has several receivable control accounts ({string.Join(", ", receivables.Select(a => a.Code))}). " +
                    "Set Accounting:DefaultReceivableControlAccountCode to the one new customers should use.")
            };
        }

        private static object Snapshot(Party p) =>
            new { p.Kind, p.Code, p.Name, p.CrmCompanyId, p.SalesCustomerId, p.ControlAccountId, p.CreditLimit, p.PaymentTermsDays, p.Phone, p.Email, p.Address, p.ContactPerson, p.IsActive };
    }
}
