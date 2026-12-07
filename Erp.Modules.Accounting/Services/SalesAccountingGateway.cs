using Erp.Core.Contracts.Accounting;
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

        /// <param name="integration">Needed only to send journals.</param>
        public SalesAccountingGateway(IAccountingUnitOfWork uow, IAccountingUserContext user, IAccountingIntegrationService? integration = null)
        {
            _uow = uow;
            _user = user;
            _integration = integration;
        }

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
