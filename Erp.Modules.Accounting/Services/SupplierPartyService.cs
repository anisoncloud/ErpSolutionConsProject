using Erp.Core.Contracts.Accounting;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Repositories;

namespace Erp.Modules.Accounting.Services
{
    /// <summary>
    /// Accounting's side of <see cref="ISupplierPartyService"/>: a directory supplier becomes an Accounting supplier when we first buy
    /// from it. This is a consequence of approving a purchase order, so it needs no Accounting permission of the person approving.
    /// </summary>
    public class SupplierPartyService : ISupplierPartyService
    {
        private const string Entity = "Party";
        private readonly IAccountingUnitOfWork _uow;
        private readonly IAccountingUserContext _user;
        private readonly IAuditService _audit;
        private readonly AccountingOptions _options;

        public SupplierPartyService(IAccountingUnitOfWork uow, IAccountingUserContext user, IAuditService audit, AccountingOptions? options = null)
        {
            _uow = uow;
            _user = user;
            _audit = audit;
            _options = options ?? new AccountingOptions();
        }

        public async Task<int> EnsureAsync(SupplierPartyRequest request, CancellationToken ct = default)
        {
            try
            {
                var suppliers = await _uow.Parties.ListAsync(_user.CompanyId, PartyKind.Supplier);
                var linked = suppliers.FirstOrDefault(p => p.PurchaseSupplierId == request.SourceSupplierId);
                if (linked is not null) return linked.Id;

                var control = await PayableControlAccountAsync();
                var code = (request.Code ?? string.Empty).Trim().ToUpperInvariant();
                if (code.Length == 0 || code.Length > 17) code = $"SUP-{request.SourceSupplierId:D5}";
                var candidate = code;
                for (var n = 2; await _uow.Parties.CodeExistsAsync(_user.CompanyId, PartyKind.Supplier, candidate); n++)
                    candidate = $"{code}-{n}";

                // Domain rules validate everything (control account kind, lengths) before anything is added.
                var party = Party.Create(_user.CompanyId, PartyKind.Supplier, candidate, request.Name, control, _user.UserName);
                party.Update(candidate, request.Name, control, request.ContactPerson, request.Phone, request.Email, request.Address,
                    request.Tin, request.Bin, creditLimit: 0, request.PaymentTermsDays, _user.UserName, hasDocuments: false);
                party.LinkPurchaseSupplier(request.SourceSupplierId, _user.UserName);
                if (!request.IsActive) party.SetActive(false, _user.UserName);

                await _uow.Parties.AddAsync(party);
                await _uow.SaveChangesAsync();
                await _audit.LogAsync("PurchaseCreate", Entity, party.Id, after: Snapshot(party));
                await _uow.SaveChangesAsync();
                return party.Id;
            }
            catch (AccountingDomainException ex) { throw new AccountingRejectedException(ex.Message); }
        }

        public async Task LinkAsync(int partyId, int sourceSupplierId, CancellationToken ct = default)
        {
            try
            {
                var party = await _uow.Parties.GetAsync(partyId, _user.CompanyId) ?? throw new AccountingDomainException("The supplier was not found in Accounting.");
                if (party.Kind != PartyKind.Supplier) throw new AccountingDomainException("This party is not a supplier.");
                if (party.PurchaseSupplierId == sourceSupplierId) return;
                var before = Snapshot(party);
                party.LinkPurchaseSupplier(sourceSupplierId, _user.UserName);
                await _audit.LogAsync("PurchaseLink", Entity, party.Id, before, Snapshot(party));
                await _uow.SaveChangesAsync();
            }
            catch (AccountingDomainException ex) { throw new AccountingRejectedException(ex.Message); }
        }

        public async Task UpdateContactAsync(int partyId, SupplierPartyRequest request, CancellationToken ct = default)
        {
            try
            {
                var party = await _uow.Parties.GetAsync(partyId, _user.CompanyId);
                if (party is null || party.Kind != PartyKind.Supplier || party.PurchaseSupplierId != request.SourceSupplierId) return;
                var before = Snapshot(party);
                if (!party.ApplyContact(request.Name, request.ContactPerson, request.Phone, request.Email, request.Address, _user.UserName)) return;
                await _audit.LogAsync("PurchaseUpdate", Entity, party.Id, before, Snapshot(party));
                await _uow.SaveChangesAsync();
            }
            catch (AccountingDomainException ex) { throw new AccountingRejectedException(ex.Message); }
        }

        /// <summary>The configured payable control account, or the only active one the chart has.</summary>
        private async Task<Account> PayableControlAccountAsync()
        {
            var accounts = await _uow.Accounts.ListAsync(_user.CompanyId);
            var configured = _options.DefaultPayableControlAccountCode?.Trim();
            if (!string.IsNullOrEmpty(configured))
                return accounts.FirstOrDefault(a => a.Code == configured)
                       ?? throw new AccountingDomainException($"The default payable account '{configured}' does not exist.");

            var payables = accounts.Where(a => a.IsControlAccount && !a.IsGroup && a.IsActive && a.AccountType == AccountType.Liability).ToList();
            return payables.Count switch
            {
                1 => payables[0],
                0 => throw new AccountingDomainException(
                    "Accounting has no payable control account for suppliers. Create a liability account marked as a control account (e.g. Accounts Payable)."),
                _ => throw new AccountingDomainException(
                    $"Accounting has several payable control accounts ({string.Join(", ", payables.Select(a => a.Code))}). " +
                    "Set Accounting:DefaultPayableControlAccountCode to the one new suppliers should use.")
            };
        }

        private static object Snapshot(Party p) =>
            new { p.Kind, p.Code, p.Name, p.PurchaseSupplierId, p.ControlAccountId, p.PaymentTermsDays, p.Phone, p.Email, p.Address, p.ContactPerson, p.IsActive };
    }
}
