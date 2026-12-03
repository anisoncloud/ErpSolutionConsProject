using Erp.Core.Contracts.Accounting;
using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Repositories;
using Erp.Modules.PurchaseInventory.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.PurchaseInventory.Services
{
    /// <summary>
    /// The supplier directory: prospects with their contacts, entered before we buy anything. A prospect becomes a supplier, and
    /// Accounting gets a supplier party for it, when the first purchase order to it is approved (see <see cref="SupplierPromotion"/>).
    /// </summary>
    public interface ISupplierDirectoryService
    {
        bool AccountingAvailable { get; }
        Task<List<SupplierListItemDto>> ListAsync(string? term, SupplierStage? stage, bool includeInactive);
        Task<SupplierDetailsDto?> GetAsync(int id);
        Task<SupplierEditDto?> GetForEditAsync(int id);
        Task<int> SaveAsync(SupplierEditDto dto);
        Task SetActiveAsync(int id, bool active);
        /// <summary>Brings Accounting suppliers that are not in the directory into it, already as suppliers (linked).</summary>
        Task<SupplierImportResult> ImportFromAccountingAsync();
    }

    public class SupplierDirectoryService : ISupplierDirectoryService
    {
        private readonly IPurchaseInventoryUnitOfWork _uow;
        private readonly IPurchaseInventoryUserContext _user;
        private readonly ISupplierPartyService? _parties;
        private readonly ISupplierQuery? _accountingSuppliers;

        public SupplierDirectoryService(IPurchaseInventoryUnitOfWork uow, IPurchaseInventoryUserContext user,
            ISupplierPartyService? parties = null, ISupplierQuery? accountingSuppliers = null)
        {
            _uow = uow;
            _user = user;
            _parties = parties;
            _accountingSuppliers = accountingSuppliers;
        }

        public bool AccountingAvailable => _parties is not null && _accountingSuppliers is not null;

        private void Require(string permission)
        {
            if (!_user.HasPermission(permission)) throw new PiDomainException("You do not have permission to do this.");
        }

        private async Task<Supplier> LoadAsync(int id) =>
            await _uow.Suppliers.Query().Include(s => s.Contacts).FirstOrDefaultAsync(s => s.Id == id && !s.IsDeleted)
            ?? throw new PiDomainException("The supplier was not found.");

        public async Task<List<SupplierListItemDto>> ListAsync(string? term, SupplierStage? stage, bool includeInactive)
        {
            var q = _uow.Suppliers.Query().AsNoTracking().Include(s => s.Contacts).Where(s => !s.IsDeleted);
            if (!includeInactive) q = q.Where(s => s.IsActive);
            if (stage == SupplierStage.Prospect) q = q.Where(s => s.AccountingPartyId == null);
            if (stage == SupplierStage.Supplier) q = q.Where(s => s.AccountingPartyId != null);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                q = q.Where(s => s.Name.Contains(t) || s.Code.Contains(t) || (s.Phone != null && s.Phone.Contains(t))
                                 || (s.Email != null && s.Email.Contains(t)) || s.Contacts.Any(c => c.Name.Contains(t)));
            }
            var rows = await q.OrderBy(s => s.Name).Take(1000).ToListAsync();
            return rows.Select(s => new SupplierListItemDto
            {
                Id = s.Id, Code = s.Code, Name = s.Name, ContactPerson = s.PrimaryContact?.Name,
                Phone = s.Phone ?? s.PrimaryContact?.Phone, Email = s.Email ?? s.PrimaryContact?.Email, IsActive = s.IsActive,
                Stage = s.IsProspect ? SupplierStage.Prospect : SupplierStage.Supplier, BecameSupplierAt = s.BecameSupplierAt
            }).ToList();
        }

        public async Task<SupplierDetailsDto?> GetAsync(int id)
        {
            var s = await _uow.Suppliers.Query().AsNoTracking().Include(x => x.Contacts).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (s is null) return null;
            var dto = new SupplierDetailsDto
            {
                AccountingPartyId = s.AccountingPartyId, BecameSupplierAt = s.BecameSupplierAt, CreatedBy = s.CreatedBy, CreatedAt = s.CreatedAt
            };
            Fill(dto, s);
            dto.Products = await _uow.SupplierProducts.Query().AsNoTracking().Include(l => l.Product)
                .Where(l => l.SupplierId == id && !l.IsDeleted).OrderBy(l => l.Product!.Code)
                .Select(l => new SupplierProductDto
                {
                    Id = l.Id, ProductId = l.ProductId, SupplierId = l.SupplierId, ProductCode = l.Product!.Code, ProductName = l.Product.Name,
                    SupplierSku = l.SupplierSku, LastPrice = l.LastPrice, LastPriceDate = l.LastPriceDate, LeadTimeDays = l.LeadTimeDays,
                    MinOrderQuantity = l.MinOrderQuantity, IsPreferred = l.IsPreferred
                }).ToListAsync();
            var orders = await _uow.PurchaseOrders.Query().AsNoTracking().Include(o => o.Lines)
                .Where(o => o.SupplierId == id && !o.IsDeleted).OrderByDescending(o => o.Id).Take(20).ToListAsync();
            dto.Orders = orders.Select(o => new SupplierOrderRefDto(o.Id, o.Number, o.OrderDate, o.Status, o.Total)).ToList();
            return dto;
        }

        public async Task<SupplierEditDto?> GetForEditAsync(int id)
        {
            var s = await _uow.Suppliers.Query().AsNoTracking().Include(x => x.Contacts).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (s is null) return null;
            var dto = new SupplierEditDto();
            Fill(dto, s);
            return dto;
        }

        private static void Fill(SupplierEditDto dto, Supplier s)
        {
            dto.Id = s.Id; dto.Code = s.Code; dto.Name = s.Name; dto.Address = s.Address; dto.Phone = s.Phone; dto.Email = s.Email;
            dto.Website = s.Website; dto.Tin = s.Tin; dto.Bin = s.Bin; dto.PaymentTermsDays = s.PaymentTermsDays; dto.Notes = s.Notes;
            dto.IsActive = s.IsActive; dto.Stage = s.IsProspect ? SupplierStage.Prospect : SupplierStage.Supplier;
            dto.Contacts = s.Contacts.Where(c => !c.IsDeleted).OrderByDescending(c => c.IsPrimary).ThenBy(c => c.Id)
                .Select(c => new SupplierContactDto { Name = c.Name, Designation = c.Designation, Phone = c.Phone, Email = c.Email, IsPrimary = c.IsPrimary })
                .ToList();
        }

        public async Task<int> SaveAsync(SupplierEditDto dto)
        {
            Require(PurchaseInventoryPermissions.SupplierManage);
            var by = _user.UserName;
            var contacts = dto.Contacts.Select(c => new SupplierContactInput(c.Name ?? string.Empty, c.Designation, c.Phone, c.Email, c.IsPrimary)).ToList();
            try
            {
                return await _uow.ExecuteInTransactionAsync(async () =>
                {
                    Supplier s;
                    if (dto.Id == 0)
                    {
                        var code = dto.Code;
                        if (string.IsNullOrWhiteSpace(code))
                        {
                            // Codes brought over from Accounting may already use the pattern: skip those.
                            do code = await DocumentNumbers.NextMasterAsync(_uow, "SUP", "SUP", by);
                            while (await _uow.Suppliers.ExistsAsync(x => x.Code == code && !x.IsDeleted));
                        }
                        s = Supplier.Create(code, dto.Name, by);
                        await _uow.Suppliers.AddAsync(s);
                    }
                    else s = await LoadAsync(dto.Id);

                    s.SetDetails(string.IsNullOrWhiteSpace(dto.Code) ? s.Code : dto.Code, dto.Name, dto.Address, dto.Phone, dto.Email, dto.Website,
                        dto.Tin, dto.Bin, dto.PaymentTermsDays, dto.Notes, by);
                    s.SetContacts(contacts, by);
                    if (dto.Id != 0 && s.IsActive != dto.IsActive) s.SetActive(dto.IsActive, by);

                    if (await _uow.Suppliers.ExistsAsync(x => x.Code == s.Code && x.Id != s.Id && !x.IsDeleted))
                        throw new PiDomainException($"The code '{s.Code}' is already used by another supplier.");
                    await _uow.SaveChangesAsync();   // the new id exists only after the insert

                    // A supplier Accounting already knows gets the new name and contact details there too.
                    if (s.AccountingPartyId is int partyId && _parties is not null)
                    {
                        try { await _parties.UpdateContactAsync(partyId, SupplierPromotion.Request(s)); }
                        catch (AccountingRejectedException ex) { throw new PiDomainException($"Accounting refused the new details: {ex.Message}"); }
                    }
                    return s.Id;
                });
            }
            catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException?.Message.Contains("IX_", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new PiDomainException("Someone else saved at the same moment, or the code is already used. Please try again.");
            }
        }

        public async Task SetActiveAsync(int id, bool active)
        {
            Require(PurchaseInventoryPermissions.SupplierManage);
            var s = await LoadAsync(id);
            s.SetActive(active, _user.UserName);
            await _uow.SaveChangesAsync();
        }

        public async Task<SupplierImportResult> ImportFromAccountingAsync()
        {
            Require(PurchaseInventoryPermissions.SupplierManage);
            var query = _accountingSuppliers ?? throw new PiDomainException("Accounting is not available.");
            var parties = _parties ?? throw new PiDomainException("Accounting is not available.");
            var by = _user.UserName;
            int imported = 0, skipped = 0;
            var messages = new List<string>();

            var linkedParties = (await _uow.Suppliers.Query().AsNoTracking().Where(s => s.AccountingPartyId != null).Select(s => s.AccountingPartyId!.Value).ToListAsync()).ToHashSet();
            var usedCodes = (await _uow.Suppliers.Query().AsNoTracking().Where(s => !s.IsDeleted).Select(s => s.Code).ToListAsync())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var p in await query.SearchAsync(null, activeOnly: false, take: 200_000))
            {
                if (linkedParties.Contains(p.Id)) { skipped++; continue; }
                if (p.PurchaseSupplierId is not null)
                {
                    skipped++;
                    messages.Add($"{p.Code} {p.Name}: already linked to directory supplier #{p.PurchaseSupplierId}.");
                    continue;
                }
                var code = p.Code;
                for (var n = 2; usedCodes.Contains(code); n++) code = $"{p.Code}-{n}";
                try
                {
                    await _uow.ExecuteInTransactionAsync(async () =>
                    {
                        var s = Supplier.Create(code, p.Name, by);
                        s.SetDetails(code, p.Name, p.Address, p.Phone, p.Email, null, p.Tin, p.Bin, Math.Clamp(p.PaymentTermsDays, 0, 365), null, by);
                        if (!string.IsNullOrWhiteSpace(p.ContactPerson))
                            s.SetContacts(new[] { new SupplierContactInput(p.ContactPerson, null, null, null, true) }, by);
                        if (!p.IsActive) s.SetActive(false, by);
                        await _uow.Suppliers.AddAsync(s);
                        await _uow.SaveChangesAsync();
                        s.MarkSupplier(p.Id, DateTime.UtcNow, by);
                        await parties.LinkAsync(p.Id, s.Id);
                        await _uow.SaveChangesAsync();
                    });
                    usedCodes.Add(code);
                    imported++;
                }
                catch (Exception ex) when (ex is PiDomainException or AccountingRejectedException or DbUpdateException)
                {
                    // The failed supplier is still tracked and would be saved again with the next one, so stop here.
                    // What was imported stays; running the import again skips it.
                    messages.Add($"{p.Code} {p.Name}: {(ex is DbUpdateException ? "could not be saved" : ex.Message)}. The import stopped here; fix this and run it again.");
                    break;
                }
            }
            return new SupplierImportResult(imported, skipped, messages);
        }
    }
}
