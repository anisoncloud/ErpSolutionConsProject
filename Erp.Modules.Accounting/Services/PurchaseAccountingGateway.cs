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

        public async Task<SystemVoucherResult> CreateDraftSupplierPaymentAsync(SupplierPaymentVoucherRequest request)
        {
            try
            {
                _user.Require(AccountingPermissions.VoucherCreate);
                var existing = await _integration.FindAsync(request.SourceModule, request.SourceKey);
                if (existing != null) return existing;
                var cash = (await _uow.Accounts.ListAsync(_user.CompanyId))
                    .FirstOrDefault(a => string.Equals(a.Code, request.CashAccountCode, StringComparison.OrdinalIgnoreCase))
                    ?? throw new AccountingDomainException($"No account with code '{request.CashAccountCode}'.");
                var dto = new VoucherSaveDto
                {
                    VoucherType = VoucherType.Payment, VoucherDate = request.Date, CashAccountId = cash.Id, PartyId = request.SupplierId,
                    PartyAmount = request.Amount, Reference = request.Reference, Narration = request.Narration, LockToSource = true
                };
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

        /// <summary>The open items of the posted vouchers among these keys, in the order of the keys.</summary>
        private async Task<List<(string Key, OpenItem Item)>> PostedItemsAsync(string module, IReadOnlyCollection<string> keys)
        {
            var found = await FindAsync(module, keys);
            var items = new List<(string, OpenItem)>();
            foreach (var key in keys.Distinct())
                if (found.TryGetValue(key, out var v) && v.Status == VoucherStatus.Posted.ToString()
                    && await _uow.OpenItems.GetByVoucherAsync(v.VoucherId) is { } item)
                    items.Add((key, item));
            return items;
        }

        public async Task<decimal> SettleAsync(SupplierSettleRequest request)
        {
            try
            {
                _user.Require(AccountingPermissions.VoucherPost);
                var module = request.SourceModule.Trim();
                var payments = (await PostedItemsAsync(module, request.PaymentKeys)).Where(p => !p.Item.IsCharge && p.Item.PartyId == request.SupplierId).ToList();
                var bills = (await PostedItemsAsync(module, request.BillKeys)).Where(b => b.Item.IsCharge && b.Item.PartyId == request.SupplierId).ToList();
                if (payments.Count == 0 || bills.Count == 0) return 0;
                var company = _user.CompanyId;
                return await _uow.ExecuteInTransactionAsync(async () =>
                {
                    var matched = 0m;
                    foreach (var (payKey, pay) in payments)
                        foreach (var (billKey, bill) in bills)
                        {
                            var amount = Math.Min(pay.OutstandingAmount, bill.OutstandingAmount);
                            if (amount <= 0) continue;
                            var prefix = $"SET:{payKey}>{billKey}";
                            var n = await _uow.Allocations.Query().CountAsync(a => a.CompanyId == company && a.SourceModule == module && a.SourceKey!.StartsWith(prefix));
                            var allocation = Allocation.Manual(company, pay, bill, amount, request.Date, _user.UserName);
                            allocation.SetSource(module, $"{prefix}:{n + 1}");
                            await _uow.Allocations.AddAsync(allocation);
                            matched += amount;
                        }
                    await _uow.SaveChangesAsync();
                    return matched;
                });
            }
            catch (AccountingDomainException ex) { throw new AccountingRejectedException(ex.Message); }
            catch (DbUpdateException) { throw new AccountingRejectedException("Accounting could not save the match. Please try again."); }
        }

        public async Task<IReadOnlyDictionary<string, OpenAmountDto>> OpenAmountsAsync(string sourceModule, IReadOnlyCollection<string> sourceKeys) =>
            (await PostedItemsAsync(sourceModule, sourceKeys)).ToDictionary(x => x.Key, x => new OpenAmountDto(x.Item.OriginalAmount, x.Item.OutstandingAmount));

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
