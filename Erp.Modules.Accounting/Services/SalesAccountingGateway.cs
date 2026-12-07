using Erp.Core.Contracts.Accounting;
using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Accounting.Services
{
    /// <summary>Accounting's side of <see cref="ISalesAccountingGateway"/> and <see cref="ISalesPostingGateway"/>.</summary>
    public class SalesAccountingGateway : ISalesAccountingGateway, ISalesPostingGateway
    {
        private readonly IAccountingUnitOfWork _uow;
        private readonly IAccountingUserContext _user;
        private readonly IAccountingIntegrationService? _integration;
        private readonly IVoucherService? _vouchers;

        /// <param name="integration">Needed only to send journals.</param>
        /// <param name="vouchers">Needed only to send invoices.</param>
        public SalesAccountingGateway(IAccountingUnitOfWork uow, IAccountingUserContext user, IAccountingIntegrationService? integration = null,
            IVoucherService? vouchers = null)
        {
            _uow = uow;
            _user = user;
            _integration = integration;
            _vouchers = vouchers;
        }

        public Task<SystemVoucherResult> CreateDraftSalesInvoiceAsync(SalesInvoiceVoucherRequest request) => PartyDocumentAsync(VoucherType.Sales, request);

        public Task<SystemVoucherResult> CreateDraftSalesCreditNoteAsync(SalesInvoiceVoucherRequest request) => PartyDocumentAsync(VoucherType.SalesCreditNote, request);

        /// <summary>A sales invoice or credit note with its VAT as Sales charged (or credited) it.</summary>
        private async Task<SystemVoucherResult> PartyDocumentAsync(VoucherType type, SalesInvoiceVoucherRequest request)
        {
            if (_integration is null || _vouchers is null) throw new AccountingRejectedException("Accounting cannot take invoices or credit notes here.");
            try
            {
                _user.Require(Security.AccountingPermissions.VoucherCreate);
                var existing = await _integration.FindAsync(request.SourceModule, request.SourceKey);
                if (existing != null) return existing;

                var accounts = (await _uow.Accounts.ListAsync(_user.CompanyId))
                    .Where(a => a.CanReceivePostings && !a.IsControlAccount && !a.IsCashAccount && !a.IsBankAccount)
                    .ToDictionary(a => a.Code, StringComparer.OrdinalIgnoreCase);
                var dto = new VoucherSaveDto
                {
                    VoucherType = type, VoucherDate = request.Date, DueDate = request.DueDate, PartyId = request.CustomerPartyId,
                    Reference = request.Reference, Narration = request.Narration,
                    Lines = request.Lines.Select(l => new VoucherLineDto
                    {
                        AccountId = accounts.TryGetValue(l.AccountCode, out var a) ? a.Id
                            : throw new AccountingDomainException($"No account with code '{l.AccountCode}' can be posted to."),
                        Amount = l.NetAmount, Narration = l.Narration, TaxCodeId = l.VatCodeId
                    }).ToList(),
                    ChargedTaxes = request.Vat.Select(v => new ChargedTaxDto { TaxCodeId = v.VatCodeId, Base = v.Base, Amount = v.Amount, RatePercent = v.RatePercent }).ToList()
                };
                return await SaveWithSourceAsync(dto, request.SourceModule, request.SourceKey);
            }
            catch (AccountingDomainException ex) { throw new AccountingRejectedException(ex.Message); }
            catch (DbUpdateException) { throw new AccountingRejectedException("Accounting could not save the voucher. Please try again."); }
        }

        /// <summary>One transaction, so a draft never exists without its source key (which would let it be sent twice).</summary>
        private async Task<SystemVoucherResult> SaveWithSourceAsync(VoucherSaveDto dto, string module, string key)
        {
            dto.LockToSource = true;
            var id = await _uow.ExecuteInTransactionAsync(async () =>
            {
                var voucherId = await _vouchers!.SaveDraftAsync(dto);
                var voucher = await _uow.Vouchers.GetWithLinesAsync(voucherId, _user.CompanyId)
                              ?? throw new AccountingDomainException("The voucher was not created.");
                voucher.SetSource(module, key);
                return voucherId;
            });
            return new SystemVoucherResult(id, false, VoucherStatus.Draft.ToString(), null);
        }

        public async Task<SystemVoucherResult> CreateDraftCustomerReceiptAsync(SalesReceiptVoucherRequest request)
        {
            if (_integration is null || _vouchers is null) throw new AccountingRejectedException("Accounting cannot take receipts here.");
            try
            {
                _user.Require(Security.AccountingPermissions.VoucherCreate);
                var existing = await _integration.FindAsync(request.SourceModule, request.SourceKey);
                if (existing != null) return existing;
                var cash = (await _uow.Accounts.ListAsync(_user.CompanyId))
                    .FirstOrDefault(a => string.Equals(a.Code, request.CashAccountCode, StringComparison.OrdinalIgnoreCase))
                    ?? throw new AccountingDomainException($"No account with code '{request.CashAccountCode}'.");
                var dto = new VoucherSaveDto
                {
                    VoucherType = VoucherType.Receipt, VoucherDate = request.Date, CashAccountId = cash.Id, PartyId = request.CustomerPartyId,
                    PartyAmount = request.Amount, Reference = request.Reference, Narration = request.Narration
                };
                return await SaveWithSourceAsync(dto, request.SourceModule, request.SourceKey);
            }
            catch (AccountingDomainException ex) { throw new AccountingRejectedException(ex.Message); }
            catch (DbUpdateException) { throw new AccountingRejectedException("Accounting could not save the voucher. Please try again."); }
        }

        public async Task MatchAsync(SalesMatchRequest request)
        {
            try
            {
                _user.Require(Security.AccountingPermissions.VoucherPost);
                var module = request.SourceModule.Trim();
                if ((await FindMatchesAsync(module, new[] { request.SourceKey })).Count > 0) return;
                var vouchers = await FindAsync(module, new[] { request.CreditSourceKey, request.InvoiceSourceKey });
                async Task<OpenItem> ItemFor(string key, string what)
                {
                    if (!vouchers.TryGetValue(key, out var v)) throw new AccountingDomainException($"The {what} has not been sent to Accounting yet.");
                    if (v.Status != VoucherStatus.Posted.ToString()) throw new AccountingDomainException($"Accounting has not posted the {what} yet.");
                    return await _uow.OpenItems.GetByVoucherAsync(v.VoucherId) ?? throw new AccountingDomainException($"The {what} has no open item in Accounting.");
                }
                var credit = await ItemFor(request.CreditSourceKey, "receipt or credit note");
                var charge = await ItemFor(request.InvoiceSourceKey, "invoice");
                await _uow.ExecuteInTransactionAsync(async () =>
                {
                    var allocation = Allocation.Manual(_user.CompanyId, credit, charge, request.Amount, request.Date, _user.UserName);
                    allocation.SetSource(module, request.SourceKey);
                    await _uow.Allocations.AddAsync(allocation);
                    await _uow.SaveChangesAsync();
                });
            }
            catch (AccountingDomainException ex) { throw new AccountingRejectedException(ex.Message); }
            catch (DbUpdateException) { throw new AccountingRejectedException("Accounting could not save the match. Please try again."); }
        }

        public async Task<IReadOnlySet<string>> FindMatchesAsync(string sourceModule, IReadOnlyCollection<string> sourceKeys)
        {
            if (sourceKeys.Count == 0) return new HashSet<string>();
            var company = _user.CompanyId;
            var keys = sourceKeys.ToList();
            var found = await _uow.Allocations.Query().AsNoTracking()
                .Where(a => !a.IsDeleted && a.IsApplied && a.CompanyId == company && a.SourceModule == sourceModule && keys.Contains(a.SourceKey!))
                .Select(a => a.SourceKey!).ToListAsync();
            return found.ToHashSet();
        }

        public async Task<IReadOnlyList<PostingAccountDto>> ListCashAccountsAsync() =>
            (await _uow.Accounts.ListAsync(_user.CompanyId))
                .Where(a => a.CanReceivePostings && (a.IsCashAccount || a.IsBankAccount))
                .OrderBy(a => a.Code, StringComparer.Ordinal)
                .Select(a => new PostingAccountDto(a.Code, a.Name)).ToList();

        public async Task<SystemVoucherResult> CreateDraftJournalAsync(SystemVoucherRequest request)
        {
            if (_integration is null) throw new AccountingRejectedException("Accounting cannot take entries here.");
            try { return await _integration.CreateDraftVoucherAsync(request); }
            catch (AccountingDomainException ex) { throw new AccountingRejectedException(ex.Message); }
        }

        public async Task<IReadOnlyDictionary<string, SystemVoucherResult>> FindAsync(string sourceModule, IReadOnlyCollection<string> sourceKeys)
        {
            if (sourceKeys.Count == 0) return new Dictionary<string, SystemVoucherResult>();
            var company = _user.CompanyId;
            var keys = sourceKeys.ToList();
            var found = await _uow.Vouchers.Query().AsNoTracking()
                .Where(v => !v.IsDeleted && v.CompanyId == company && v.SourceModule == sourceModule && keys.Contains(v.SourceKey!))
                .Select(v => new { v.SourceKey, v.Id, v.Status, v.VoucherNo }).ToListAsync();
            return found.ToDictionary(v => v.SourceKey!, v => new SystemVoucherResult(v.Id, true, v.Status.ToString(), v.VoucherNo));
        }

        public async Task<IReadOnlyList<PostingAccountDto>> ListPostingAccountsAsync() =>
            (await _uow.Accounts.ListAsync(_user.CompanyId))
                .Where(a => a.CanReceivePostings && !a.IsControlAccount && !a.IsCashAccount && !a.IsBankAccount)
                .OrderBy(a => a.Code, StringComparer.Ordinal)
                .Select(a => new PostingAccountDto(a.Code, a.Name)).ToList();

        public async Task<IReadOnlyList<SalesTaxCodeDto>> ListSalesTaxCodesAsync()
        {
            var company = _user.CompanyId;
            var today = DateTime.Today;
            var codes = await _uow.TaxCodes.FindAsync(t => !t.IsDeleted && t.IsActive && t.CompanyId == company);
            return codes
                // A code without a ledger account cannot be posted, so it is not offered.
                .Where(t => t.LedgerAccountId != null && t.IsEffectiveOn(today) && t.Kind == TaxKind.OutputVat)
                .OrderBy(t => t.Code)
                .Select(t => new SalesTaxCodeDto(t.Id, t.Code, t.Name, t.RatePercent)).ToList();
        }
    }
}
