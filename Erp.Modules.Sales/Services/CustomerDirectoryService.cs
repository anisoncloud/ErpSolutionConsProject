using Erp.Core.Contracts.Accounting;
using Erp.Core.Contracts.Crm;
using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Repositories;
using Erp.Modules.Sales.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Sales.Services
{
    /// <summary>
    /// The sales customer directory: customers from CRM, entered by hand, or (later) created at the POS, with their contacts. A prospect
    /// becomes a customer, and Accounting gets a customer party for it, through <see cref="CustomerPromotion"/>.
    /// </summary>
    public interface ICustomerDirectoryService
    {
        bool AccountingAvailable { get; }
        bool CrmAvailable { get; }
        Task<List<CustomerListItemDto>> ListAsync(string? term, CustomerStage? stage, bool includeInactive);
        Task<CustomerDetailsDto?> GetAsync(int id);
        Task<CustomerEditDto?> GetForEditAsync(int id);
        /// <summary>Refuses a phone number another customer already has, unless <see cref="CustomerEditDto.AllowDuplicatePhone"/>.</summary>
        Task<int> SaveAsync(CustomerEditDto dto);
        Task SetActiveAsync(int id, bool active);
        /// <summary>Other customers with this phone number (however it is typed).</summary>
        Task<List<CustomerMatchDto>> FindByPhoneAsync(string? phone, int? excludeId = null);
        Task<List<CrmCompanyChoice>> SearchCrmAsync(string? term);
        /// <summary>The directory customer for this CRM company, created if there is none. Linked at once if Accounting already has a party for it.</summary>
        Task<int> AddFromCrmAsync(int crmCompanyId);
        /// <summary>Brings Accounting customers that are not in the directory into it, already as customers (linked).</summary>
        Task<CustomerImportResult> ImportFromAccountingAsync();
    }

    public class CustomerDirectoryService : ICustomerDirectoryService
    {
        private readonly ISalesUnitOfWork _uow;
        private readonly ISalesUserContext _user;
        private readonly ISalesCustomerPartyService? _parties;
        private readonly ICrmCustomerQuery? _crm;

        public CustomerDirectoryService(ISalesUnitOfWork uow, ISalesUserContext user, ISalesCustomerPartyService? parties = null, ICrmCustomerQuery? crm = null)
        {
            _uow = uow;
            _user = user;
            _parties = parties;
            _crm = crm;
        }

        public bool AccountingAvailable => _parties is not null;
        public bool CrmAvailable => _crm is not null;

        private void Require(string permission)
        {
            if (!_user.HasPermission(permission)) throw new SalesDomainException("You do not have permission to do this.");
        }

        private async Task<Customer> LoadAsync(int id) =>
            await _uow.Customers.Query().Include(c => c.Contacts).FirstOrDefaultAsync(c => c.Id == id && !c.IsDeleted)
            ?? throw new SalesDomainException("The customer was not found.");

        public async Task<List<CustomerListItemDto>> ListAsync(string? term, CustomerStage? stage, bool includeInactive)
        {
            var q = _uow.Customers.Query().AsNoTracking().Include(c => c.Contacts).Where(c => !c.IsDeleted);
            if (!includeInactive) q = q.Where(c => c.IsActive);
            if (stage == CustomerStage.Prospect) q = q.Where(c => c.AccountingPartyId == null);
            if (stage == CustomerStage.Customer) q = q.Where(c => c.AccountingPartyId != null);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                var key = Customer.KeyOf(t);
                q = q.Where(c => c.Name.Contains(t) || c.Code.Contains(t) || (c.Email != null && c.Email.Contains(t))
                                 || (key != null && c.PhoneKey != null && c.PhoneKey.Contains(key)) || c.Contacts.Any(x => x.Name.Contains(t)));
            }
            var rows = await q.OrderByDescending(c => c.IsWalkIn).ThenBy(c => c.Name).Take(1000).ToListAsync();
            return rows.Select(c => new CustomerListItemDto
            {
                Id = c.Id, Code = c.Code, Name = c.Name, ContactPerson = c.PrimaryContact?.Name,
                Phone = c.Phone ?? c.PrimaryContact?.Phone, Email = c.Email ?? c.PrimaryContact?.Email, IsActive = c.IsActive,
                IsWalkIn = c.IsWalkIn, FromCrm = c.CrmCompanyId != null, Stage = StageOf(c)
            }).ToList();
        }

        public async Task<CustomerDetailsDto?> GetAsync(int id)
        {
            var c = await _uow.Customers.Query().AsNoTracking().Include(x => x.Contacts).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (c is null) return null;
            var dto = new CustomerDetailsDto
            {
                AccountingPartyId = c.AccountingPartyId, BecameCustomerAt = c.BecameCustomerAt, ClientId = c.ClientId,
                CreatedBy = c.CreatedBy, CreatedAt = c.CreatedAt
            };
            Fill(dto, c);
            return dto;
        }

        public async Task<CustomerEditDto?> GetForEditAsync(int id)
        {
            var c = await _uow.Customers.Query().AsNoTracking().Include(x => x.Contacts).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (c is null) return null;
            var dto = new CustomerEditDto();
            Fill(dto, c);
            return dto;
        }

        private static CustomerStage StageOf(Customer c) => c.IsProspect ? CustomerStage.Prospect : CustomerStage.Customer;

        private static void Fill(CustomerEditDto dto, Customer c)
        {
            dto.Id = c.Id; dto.Code = c.Code; dto.Name = c.Name; dto.Address = c.Address; dto.Phone = c.Phone; dto.Email = c.Email;
            dto.Tin = c.Tin; dto.Bin = c.Bin; dto.CreditLimit = c.CreditLimit; dto.PaymentTermsDays = c.PaymentTermsDays; dto.Notes = c.Notes;
            dto.IsActive = c.IsActive; dto.IsWalkIn = c.IsWalkIn; dto.CrmCompanyId = c.CrmCompanyId; dto.Stage = StageOf(c);
            dto.Contacts = c.Contacts.Where(x => !x.IsDeleted).OrderByDescending(x => x.IsPrimary).ThenBy(x => x.Id)
                .Select(x => new CustomerContactDto { Name = x.Name, Designation = x.Designation, Phone = x.Phone, Email = x.Email, IsPrimary = x.IsPrimary })
                .ToList();
        }

        public async Task<List<CustomerMatchDto>> FindByPhoneAsync(string? phone, int? excludeId = null)
        {
            var key = Customer.KeyOf(phone);
            if (key is null) return new List<CustomerMatchDto>();
            return await _uow.Customers.Query().AsNoTracking()
                .Where(c => !c.IsDeleted && c.PhoneKey == key && (excludeId == null || c.Id != excludeId))
                .OrderBy(c => c.Name)
                .Select(c => new CustomerMatchDto(c.Id, c.Code, c.Name, c.Phone, c.IsActive)).ToListAsync();
        }

        private async Task<string> NewCodeAsync(string? by)
        {
            string code;
            // Codes brought over from Accounting may already use the pattern: skip those.
            do code = await DocumentNumbers.NextMasterAsync(_uow, "CUS", "CUS", by);
            while (await _uow.Customers.ExistsAsync(x => x.Code == code && !x.IsDeleted));
            return code;
        }

        public async Task<int> SaveAsync(CustomerEditDto dto)
        {
            Require(SalesPermissions.CustomerManage);
            var by = _user.UserName;
            var contacts = dto.Contacts.Select(c => new CustomerContactInput(c.Name ?? string.Empty, c.Designation, c.Phone, c.Email, c.IsPrimary)).ToList();
            try
            {
                return await _uow.ExecuteInTransactionAsync(async () =>
                {
                    Customer c;
                    if (dto.Id == 0)
                    {
                        var code = string.IsNullOrWhiteSpace(dto.Code) ? await NewCodeAsync(by) : dto.Code;
                        c = Customer.Create(code, dto.Name, null, by);
                        await _uow.Customers.AddAsync(c);
                    }
                    else c = await LoadAsync(dto.Id);

                    var phoneChanged = Customer.KeyOf(dto.Phone) != c.PhoneKey || dto.Id == 0;
                    c.SetDetails(string.IsNullOrWhiteSpace(dto.Code) ? c.Code : dto.Code, dto.Name, dto.Address, dto.Phone, dto.Email,
                        dto.Tin, dto.Bin, dto.CreditLimit, dto.PaymentTermsDays, dto.Notes, by);
                    c.SetContacts(contacts, by);
                    if (dto.Id != 0 && c.IsActive != dto.IsActive) c.SetActive(dto.IsActive, by);

                    if (await _uow.Customers.ExistsAsync(x => x.Code == c.Code && x.Id != c.Id && !x.IsDeleted))
                        throw new SalesDomainException($"The code '{c.Code}' is already used by another customer.");
                    if (phoneChanged && !dto.AllowDuplicatePhone)
                    {
                        var same = await FindByPhoneAsync(dto.Phone, dto.Id == 0 ? null : dto.Id);
                        if (same.Count > 0)
                            throw new SalesDomainException(
                                $"This phone number is already used by {string.Join(", ", same.Take(3).Select(m => $"{m.Code} {m.Name}"))}. " +
                                "Use that customer, or tick \"Save anyway\" if this really is someone else.");
                    }
                    await _uow.SaveChangesAsync();   // the new id exists only after the insert

                    // A customer Accounting already knows gets the new name and contact details there too.
                    if (c.AccountingPartyId is int partyId && _parties is not null)
                    {
                        try { await _parties.UpdateContactAsync(partyId, CustomerPromotion.Request(c)); }
                        catch (AccountingRejectedException ex) { throw new SalesDomainException($"Accounting refused the new details: {ex.Message}"); }
                    }
                    return c.Id;
                });
            }
            catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException?.Message.Contains("IX_", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new SalesDomainException("Someone else saved at the same moment, or the code is already used. Please try again.");
            }
        }

        public async Task SetActiveAsync(int id, bool active)
        {
            Require(SalesPermissions.CustomerManage);
            var c = await LoadAsync(id);
            c.SetActive(active, _user.UserName);
            await _uow.SaveChangesAsync();
        }

        public async Task<List<CrmCompanyChoice>> SearchCrmAsync(string? term)
        {
            if (_crm is null) return new List<CrmCompanyChoice>();
            var found = await _crm.SearchAsync(term, 50, CancellationToken.None);
            var ids = found.Select(f => f.Id).ToList();
            var inDirectory = await _uow.Customers.Query().AsNoTracking()
                .Where(c => !c.IsDeleted && c.CrmCompanyId != null && ids.Contains(c.CrmCompanyId.Value))
                .Select(c => new { c.Id, Crm = c.CrmCompanyId!.Value }).ToListAsync();
            var map = inDirectory.ToDictionary(x => x.Crm, x => x.Id);
            return found.Select(f => new CrmCompanyChoice(f.Id, f.Name, f.Phone ?? f.PrimaryContactPhone, f.Email ?? f.PrimaryContactEmail,
                f.Address, f.IsActive, map.TryGetValue(f.Id, out var id) ? id : null)).ToList();
        }

        public async Task<int> AddFromCrmAsync(int crmCompanyId)
        {
            Require(SalesPermissions.CustomerManage);
            var crm = _crm ?? throw new SalesDomainException("The CRM module is not available.");
            var existing = await _uow.Customers.Query().AsNoTracking().FirstOrDefaultAsync(c => c.CrmCompanyId == crmCompanyId && !c.IsDeleted);
            if (existing is not null) return existing.Id;

            var company = await crm.GetByIdAsync(crmCompanyId, CancellationToken.None) ?? throw new SalesDomainException("The CRM company was not found.");
            // CRM may already have made an Accounting customer for it (when it was won): link to it straight away.
            CustomerPartyDto? party = null;
            if (_parties is not null)
                party = (await _parties.ListCustomersAsync()).FirstOrDefault(p => p.CrmCompanyId == crmCompanyId && p.SalesCustomerId is null);

            var by = _user.UserName;
            try
            {
                return await _uow.ExecuteInTransactionAsync(async () =>
                {
                    var c = Customer.Create(await NewCodeAsync(by), company.Name, null, by);
                    c.SetDetails(c.Code, company.Name, company.Address, company.Phone ?? company.PrimaryContactPhone, company.Email ?? company.PrimaryContactEmail,
                        party?.Tin, party?.Bin, party?.CreditLimit ?? 0, Math.Clamp(party?.PaymentTermsDays ?? 30, 0, 365), null, by);
                    if (!string.IsNullOrWhiteSpace(company.PrimaryContactName))
                        c.SetContacts(new[] { new CustomerContactInput(company.PrimaryContactName, null, company.PrimaryContactPhone, company.PrimaryContactEmail, true) }, by);
                    c.LinkCrm(crmCompanyId, by);
                    if (!company.IsActive) c.SetActive(false, by);
                    await _uow.Customers.AddAsync(c);
                    await _uow.SaveChangesAsync();

                    if (party is not null)
                    {
                        try { await _parties!.LinkAsync(party.Id, c.Id); }
                        catch (AccountingRejectedException ex) { throw new SalesDomainException($"Accounting refused the link: {ex.Message}"); }
                        c.MarkCustomer(party.Id, DateTime.UtcNow, by);
                        await _uow.SaveChangesAsync();
                    }
                    return c.Id;
                });
            }
            catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException?.Message.Contains("IX_", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new SalesDomainException("Someone else added this company at the same moment. Please try again.");
            }
        }

        public async Task<CustomerImportResult> ImportFromAccountingAsync()
        {
            Require(SalesPermissions.CustomerManage);
            var parties = _parties ?? throw new SalesDomainException("Accounting is not available.");
            var by = _user.UserName;
            int imported = 0, linked = 0, skipped = 0;
            var messages = new List<string>();

            var directory = await _uow.Customers.Query().AsNoTracking().Where(c => !c.IsDeleted)
                .Select(c => new { c.Id, c.Code, c.AccountingPartyId, c.CrmCompanyId }).ToListAsync();
            var linkedParties = directory.Where(c => c.AccountingPartyId != null).Select(c => c.AccountingPartyId!.Value).ToHashSet();
            var prospectsByCrm = directory.Where(c => c.AccountingPartyId == null && c.CrmCompanyId != null).ToDictionary(c => c.CrmCompanyId!.Value, c => c.Id);
            var usedCodes = directory.Select(c => c.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var p in await parties.ListCustomersAsync())
            {
                if (linkedParties.Contains(p.Id)) { skipped++; continue; }
                if (p.SalesCustomerId is not null)
                {
                    skipped++;
                    messages.Add($"{p.Code} {p.Name}: already linked to directory customer #{p.SalesCustomerId}.");
                    continue;
                }
                try
                {
                    // A prospect added from the same CRM company is the same customer: link it rather than adding a second entry.
                    if (p.CrmCompanyId is int crm && prospectsByCrm.TryGetValue(crm, out var prospectId))
                    {
                        await _uow.ExecuteInTransactionAsync(async () =>
                        {
                            var c = await LoadAsync(prospectId);
                            c.MarkCustomer(p.Id, DateTime.UtcNow, by);
                            await parties.LinkAsync(p.Id, c.Id);
                            await _uow.SaveChangesAsync();
                            return 0;
                        });
                        prospectsByCrm.Remove(crm);
                        linked++;
                        continue;
                    }

                    var code = p.Code;
                    for (var n = 2; usedCodes.Contains(code); n++) code = $"{p.Code}-{n}";
                    await _uow.ExecuteInTransactionAsync(async () =>
                    {
                        var c = Customer.Create(code, p.Name, null, by);
                        c.SetDetails(code, p.Name, p.Address, p.Phone, p.Email, p.Tin, p.Bin, p.CreditLimit, Math.Clamp(p.PaymentTermsDays, 0, 365), null, by);
                        if (!string.IsNullOrWhiteSpace(p.ContactPerson))
                            c.SetContacts(new[] { new CustomerContactInput(p.ContactPerson, null, null, null, true) }, by);
                        if (p.CrmCompanyId is int crmId && !directory.Any(d => d.CrmCompanyId == crmId)) c.LinkCrm(crmId, by);
                        if (!p.IsActive) c.SetActive(false, by);
                        await _uow.Customers.AddAsync(c);
                        await _uow.SaveChangesAsync();
                        c.MarkCustomer(p.Id, DateTime.UtcNow, by);
                        await parties.LinkAsync(p.Id, c.Id);
                        await _uow.SaveChangesAsync();
                        return 0;
                    });
                    usedCodes.Add(code);
                    imported++;
                }
                catch (Exception ex) when (ex is SalesDomainException or AccountingRejectedException or DbUpdateException)
                {
                    // The failed customer is still tracked and would be saved again with the next one, so stop here.
                    // What was imported stays; running the import again skips it.
                    messages.Add($"{p.Code} {p.Name}: {(ex is DbUpdateException ? "could not be saved" : ex.Message)}. The import stopped here; fix this and run it again.");
                    break;
                }
            }
            return new CustomerImportResult(imported, linked, skipped, messages);
        }
    }
}
