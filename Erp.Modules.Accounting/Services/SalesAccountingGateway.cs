using Erp.Core.Contracts.Accounting;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Repositories;

namespace Erp.Modules.Accounting.Services
{
    /// <summary>Accounting's side of <see cref="ISalesAccountingGateway"/>.</summary>
    public class SalesAccountingGateway : ISalesAccountingGateway
    {
        private readonly IAccountingUnitOfWork _uow;
        private readonly IAccountingUserContext _user;

        public SalesAccountingGateway(IAccountingUnitOfWork uow, IAccountingUserContext user)
        {
            _uow = uow;
            _user = user;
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
