using Erp.Core.Contracts.Accounting;
using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Repositories;
using Erp.Modules.Sales.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Sales.Services
{
    /// <summary>The accounts sales post to and the default VAT code.</summary>
    public interface ISalesSettingsService
    {
        /// <summary>False when Accounting is not wired in; the settings can then be read but not saved.</summary>
        bool Available { get; }
        Task<SalesSettingsDto> GetAsync();
        Task<IReadOnlyList<PostingAccountDto>> ListAccountsAsync();
        Task<IReadOnlyList<SalesTaxCodeDto>> ListVatCodesAsync();
        /// <summary>Accounting's cash and bank accounts, for the till's payment methods.</summary>
        Task<IReadOnlyList<PostingAccountDto>> ListCashAccountsAsync();
        /// <summary>Accounting's customers, for the walk-in party.</summary>
        Task<IReadOnlyList<CustomerPartyDto>> ListCustomerPartiesAsync();
        Task SaveAsync(SalesSettingsDto dto);
    }

    public class SalesSettingsService : ISalesSettingsService
    {
        private readonly ISalesUnitOfWork _uow;
        private readonly ISalesUserContext _user;
        private readonly ISalesAccountingGateway? _accounting;
        private readonly ISalesPostingGateway? _posting;
        private readonly ISalesCustomerPartyService? _parties;

        public SalesSettingsService(ISalesUnitOfWork uow, ISalesUserContext user, ISalesAccountingGateway? accounting = null,
            ISalesPostingGateway? posting = null, ISalesCustomerPartyService? parties = null)
        {
            _uow = uow;
            _user = user;
            _accounting = accounting;
            _posting = posting;
            _parties = parties;
        }

        public async Task<IReadOnlyList<PostingAccountDto>> ListCashAccountsAsync() =>
            _posting is null ? Array.Empty<PostingAccountDto>() : await _posting.ListCashAccountsAsync();

        public async Task<IReadOnlyList<CustomerPartyDto>> ListCustomerPartiesAsync() =>
            _parties is null ? Array.Empty<CustomerPartyDto>() : await _parties.ListCustomersAsync();

        public bool Available => _accounting is not null;

        private ISalesAccountingGateway Gateway => _accounting ?? throw new SalesDomainException("Accounting is not available.");

        public async Task<SalesSettingsDto> GetAsync()
        {
            var s = await _uow.SalesSettings.Query().AsNoTracking().FirstOrDefaultAsync() ?? new SalesSettings();
            return new SalesSettingsDto
            {
                ProductIncomeAccount = s.ProductIncomeAccount, ServiceIncomeAccount = s.ServiceIncomeAccount,
                CostOfSalesAccount = s.CostOfSalesAccount, SalesDiscountAccount = s.SalesDiscountAccount,
                CashOverShortAccount = s.CashOverShortAccount, DefaultVatCodeId = s.DefaultVatCodeId,
                DiscountLimitPercent = s.DiscountLimitPercent, CreditLimitAction = s.CreditLimitAction, QuotationValidDays = s.QuotationValidDays, PosPriceTolerance = s.PosPriceTolerance,
                PosWalkInPartyId = s.PosWalkInPartyId, PosCashAccount = s.PosCashAccount, PosCardAccount = s.PosCardAccount, PosWalletAccount = s.PosWalletAccount,
                ReceiptHeader = s.ReceiptHeader, ReceiptFooter = s.ReceiptFooter
            };
        }

        public async Task<IReadOnlyList<PostingAccountDto>> ListAccountsAsync() =>
            _accounting is null ? Array.Empty<PostingAccountDto>() : await _accounting.ListPostingAccountsAsync();

        public async Task<IReadOnlyList<SalesTaxCodeDto>> ListVatCodesAsync() =>
            _accounting is null ? Array.Empty<SalesTaxCodeDto>() : await _accounting.ListSalesTaxCodesAsync();

        public async Task SaveAsync(SalesSettingsDto dto)
        {
            if (!_user.HasPermission(SalesPermissions.PostingManage)) throw new SalesDomainException("You do not have permission to do this.");

            var settings = await _uow.SalesSettings.Query().FirstOrDefaultAsync();
            if (settings is null)
            {
                settings = new SalesSettings { CreatedBy = _user.UserName };
                await _uow.SalesSettings.AddAsync(settings);
            }
            settings.ProductIncomeAccount = (dto.ProductIncomeAccount ?? "").Trim();
            settings.ServiceIncomeAccount = (dto.ServiceIncomeAccount ?? "").Trim();
            settings.CostOfSalesAccount = (dto.CostOfSalesAccount ?? "").Trim();
            settings.SalesDiscountAccount = (dto.SalesDiscountAccount ?? "").Trim();
            settings.CashOverShortAccount = (dto.CashOverShortAccount ?? "").Trim();
            settings.DefaultVatCodeId = dto.DefaultVatCodeId;
            settings.DiscountLimitPercent = dto.DiscountLimitPercent;
            settings.CreditLimitAction = dto.CreditLimitAction;
            settings.QuotationValidDays = dto.QuotationValidDays;
            settings.PosPriceTolerance = dto.PosPriceTolerance;
            settings.PosWalkInPartyId = dto.PosWalkInPartyId;
            settings.PosCashAccount = (dto.PosCashAccount ?? "").Trim();
            settings.PosCardAccount = (dto.PosCardAccount ?? "").Trim();
            settings.PosWalletAccount = (dto.PosWalletAccount ?? "").Trim();
            settings.ReceiptHeader = string.IsNullOrWhiteSpace(dto.ReceiptHeader) ? null : dto.ReceiptHeader.Trim();
            settings.ReceiptFooter = string.IsNullOrWhiteSpace(dto.ReceiptFooter) ? null : dto.ReceiptFooter.Trim();
            settings.UpdatedBy = _user.UserName;
            settings.UpdatedAt = DateTime.UtcNow;
            settings.Validate();

            var known = (await Gateway.ListPostingAccountsAsync()).Select(a => a.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = new[] { settings.ProductIncomeAccount, settings.ServiceIncomeAccount, settings.CostOfSalesAccount,
                                  settings.SalesDiscountAccount, settings.CashOverShortAccount }
                .FirstOrDefault(c => c.Length > 0 && !known.Contains(c));
            if (missing is not null) throw new SalesDomainException($"The account '{missing}' cannot be posted to.");

            // The till's accounts and walk-in party are optional here; sending a session to Accounting needs them.
            var tillAccounts = new[] { settings.PosCashAccount, settings.PosCardAccount, settings.PosWalletAccount }.Where(c => c.Length > 0).ToList();
            if (tillAccounts.Count > 0)
            {
                var cash = (await ListCashAccountsAsync()).Select(a => a.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var notCash = tillAccounts.FirstOrDefault(c => !cash.Contains(c));
                if (notCash is not null) throw new SalesDomainException($"The account '{notCash}' is not a cash or bank account.");
            }
            if (settings.PosWalkInPartyId is int party && (await ListCustomerPartiesAsync()).All(p => p.Id != party))
                throw new SalesDomainException("The walk-in customer for the till is not an Accounting customer.");

            if (!(await Gateway.ListSalesTaxCodesAsync()).Any(t => t.Id == settings.DefaultVatCodeId))
                throw new SalesDomainException("The default VAT code is not an active output VAT code with a ledger account.");

            await _uow.SaveChangesAsync();
        }
    }
}
