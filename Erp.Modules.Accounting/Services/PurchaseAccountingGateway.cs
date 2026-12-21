using Erp.Core.Contracts.Accounting;
using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Repositories;
using Erp.Modules.Accounting.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Accounting.Services
{
    /// <summary>Accounting's side of <see cref="IPurchaseAccountingGateway"/>.</summary>
    public class PurchaseAccountingGateway : IPurchaseAccountingGateway
    {
        private readonly IAccountingUnitOfWork _uow;
        private readonly IAccountingUserContext _user;
        private readonly IAccountingIntegrationService _integration;
        private readonly IVoucherService _vouchers;

        public PurchaseAccountingGateway(IAccountingUnitOfWork uow, IAccountingUserContext user,
            IAccountingIntegrationService integration, IVoucherService vouchers)
        {
            _uow = uow;
            _user = user;
            _integration = integration;
            _vouchers = vouchers;
        }

        private async Task<List<Account>> OrdinaryAccountsAsync() =>
            (await _uow.Accounts.ListAsync(_user.CompanyId))
                .Where(a => a.CanReceivePostings && !a.IsControlAccount && !a.IsCashAccount && !a.IsBankAccount)
                .OrderBy(a => a.Code, StringComparer.Ordinal).ToList();

        public async Task<IReadOnlyList<PostingAccountDto>> ListPostingAccountsAsync() =>
            (await OrdinaryAccountsAsync()).Select(a => new PostingAccountDto(a.Code, a.Name)).ToList();

        public async Task<IReadOnlyList<PostingAccountDto>> ListCashAccountsAsync() =>
            (await _uow.Accounts.ListAsync(_user.CompanyId))
                .Where(a => a.CanReceivePostings && (a.IsCashAccount || a.IsBankAccount))
                .OrderBy(a => a.Code, StringComparer.Ordinal)
                .Select(a => new PostingAccountDto(a.Code, a.Name)).ToList();

        public async Task<IReadOnlyList<PurchaseTaxCodeDto>> ListPurchaseTaxCodesAsync()
        {
            var company = _user.CompanyId;
            var today = DateTime.Today;
            var codes = await _uow.TaxCodes.FindAsync(t => !t.IsDeleted && t.IsActive && t.CompanyId == company);
            return codes
                // A code without a ledger account cannot be posted, so it is not offered.
                .Where(t => t.LedgerAccountId != null && t.IsEffectiveOn(today) && t.Kind is TaxKind.InputVat or TaxKind.Tds or TaxKind.Vds)
                .OrderBy(t => t.Code)
                .Select(t => new PurchaseTaxCodeDto(t.Id, t.Code, t.Name, t.RatePercent, t.IsDeduction)).ToList();
        }

        public async Task<SystemVoucherResult> CreateDraftJournalAsync(SystemVoucherRequest request)
        {
            try { return await _integration.CreateDraftVoucherAsync(request); }
            catch (AccountingDomainException ex) { throw new AccountingRejectedException(ex.Message); }
        }

        public async Task<SystemVoucherResult> CreateDraftPurchaseAsync(PurchaseVoucherRequest request)
        {
            try
            {
                _user.Require(AccountingPermissions.VoucherCreate);
                var existing = await _integration.FindAsync(request.SourceModule, request.SourceKey);
                if (existing != null) return existing;

                var accounts = (await OrdinaryAccountsAsync()).ToDictionary(a => a.Code, StringComparer.OrdinalIgnoreCase);
                var dto = new VoucherSaveDto
                {
                    VoucherType = VoucherType.Purchase, VoucherDate = request.Date, DueDate = request.DueDate, PartyId = request.SupplierId,
                    Reference = request.Reference, Narration = request.Narration, WithholdingCodeId = request.WithholdingCodeId,
                    Lines = request.Lines.Select(l => new VoucherLineDto
                    {
                        AccountId = accounts.TryGetValue(l.AccountCode, out var a) ? a.Id
                            : throw new AccountingDomainException($"No account with code '{l.AccountCode}' can be posted to."),
                        Amount = l.Amount, Narration = l.Narration, CostCenter = l.CostCenter, TaxCodeId = request.VatCodeId
                    }).ToList()
                };

                // One transaction, so a draft never exists without its source key (which would let it be sent twice).
                var id = await _uow.ExecuteInTransactionAsync(async () =>
                {
                    var voucherId = await _vouchers.SaveDraftAsync(dto);
                    var voucher = await _uow.Vouchers.GetWithLinesAsync(voucherId, _user.CompanyId)
                                  ?? throw new AccountingDomainException("The voucher was not created.");
                    voucher.SetSource(request.SourceModule, request.SourceKey);
                    return voucherId;
                });
                return new SystemVoucherResult(id, false, VoucherStatus.Draft.ToString(), null);
            }
            catch (AccountingDomainException ex) { throw new AccountingRejectedException(ex.Message); }
            catch (DbUpdateException) { throw new AccountingRejectedException("Accounting could not save the voucher. Please try again."); }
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
    }
}
