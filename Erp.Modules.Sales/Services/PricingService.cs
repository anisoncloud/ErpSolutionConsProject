using Erp.Core.Contracts.Accounting;
using Erp.Core.Contracts.Inventory;
using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Repositories;
using Erp.Modules.Sales.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Sales.Services
{
    /// <summary>
    /// Selling prices. Goods sell at the product's one price; a service sells only at the price agreed with the customer (no fallback,
    /// and nobody types a price on a document). The VAT code is the customer price's, else the product's, else the Sales default.
    /// </summary>
    public interface IPricingService
    {
        bool Available { get; }
        Task<List<CustomerPriceDto>> ListCustomerPricesAsync(int customerId, bool includeHistory);
        Task<int> SetCustomerPriceAsync(CustomerPriceEditDto dto);
        Task EndCustomerPriceAsync(int priceId, DateTime lastDay);
        /// <summary>Active service items, for choosing what a customer price is for.</summary>
        Task<IReadOnlyList<CatalogItemDto>> SearchServicesAsync(string? term);
        Task<IReadOnlyList<SalesTaxCodeDto>> ListVatCodesAsync();
        /// <summary>Active goods and services that can go on a sales document.</summary>
        Task<IReadOnlyList<CatalogItemDto>> ListSellableItemsAsync();
        /// <summary>The price and VAT to sell <paramref name="productId"/> at on <paramref name="date"/>; refused when there is none.</summary>
        Task<LinePrice> PriceAsync(int? customerId, int productId, DateTime date);
    }

    public class PricingService : IPricingService
    {
        private readonly ISalesUnitOfWork _uow;
        private readonly ISalesUserContext _user;
        private readonly IProductCatalogQuery? _catalog;
        private readonly ISalesAccountingGateway? _accounting;

        public PricingService(ISalesUnitOfWork uow, ISalesUserContext user, IProductCatalogQuery? catalog = null, ISalesAccountingGateway? accounting = null)
        {
            _uow = uow;
            _user = user;
            _catalog = catalog;
            _accounting = accounting;
        }

        public bool Available => _catalog is not null;

        private IProductCatalogQuery Catalog => _catalog ?? throw new SalesDomainException("The product catalog is not available.");

        public async Task<IReadOnlyList<SalesTaxCodeDto>> ListVatCodesAsync() =>
            _accounting is null ? Array.Empty<SalesTaxCodeDto>() : await _accounting.ListSalesTaxCodesAsync();

        public async Task<IReadOnlyList<CatalogItemDto>> ListSellableItemsAsync() =>
            _catalog is null ? Array.Empty<CatalogItemDto>() : await _catalog.SearchAsync(null, null, activeOnly: true, take: 1000);

        public async Task<IReadOnlyList<CatalogItemDto>> SearchServicesAsync(string? term) =>
            _catalog is null ? Array.Empty<CatalogItemDto>() : await _catalog.SearchAsync(term, CatalogItemKind.Service, activeOnly: true, take: 200);

        public async Task<List<CustomerPriceDto>> ListCustomerPricesAsync(int customerId, bool includeHistory)
        {
            var today = DateTime.Today;
            var rows = await _uow.CustomerPrices.Query().AsNoTracking()
                .Where(p => p.CustomerId == customerId && !p.IsDeleted && (includeHistory || p.ValidTo == null || p.ValidTo >= today))
                .ToListAsync();
            var items = _catalog is null ? new Dictionary<int, CatalogItemDto>()
                : (await _catalog.GetByIdsAsync(rows.Select(r => r.ProductId))).ToDictionary(i => i.Id);
            var vat = (await ListVatCodesAsync()).ToDictionary(t => t.Id);
            return rows
                .Select(p => new CustomerPriceDto
                {
                    Id = p.Id, CustomerId = p.CustomerId, ProductId = p.ProductId,
                    ProductCode = items.TryGetValue(p.ProductId, out var i) ? i.Code : $"#{p.ProductId}", ProductName = i?.Name ?? "(not found)",
                    Price = p.Price, PriceIncludesVat = p.PriceIncludesVat, VatCodeId = p.VatCodeId,
                    VatCodeLabel = p.VatCodeId is int v ? (vat.TryGetValue(v, out var t) ? $"{t.Code} ({t.RatePercent:0.##}%)" : $"#{v} (not active)") : null,
                    ValidFrom = p.ValidFrom, ValidTo = p.ValidTo, Note = p.Note, ChangedBy = p.UpdatedBy ?? p.CreatedBy, IsCurrent = p.IsValidOn(today)
                })
                .OrderBy(p => p.ProductCode).ThenByDescending(p => p.ValidFrom).ToList();
        }

        public async Task<int> SetCustomerPriceAsync(CustomerPriceEditDto dto)
        {
            if (!_user.HasPermission(SalesPermissions.PriceManage)) throw new SalesDomainException("You do not have permission to do this.");
            var by = _user.UserName;
            var customer = await _uow.Customers.Query().AsNoTracking().FirstOrDefaultAsync(c => c.Id == dto.CustomerId && !c.IsDeleted)
                           ?? throw new SalesDomainException("The customer was not found.");
            if (customer.IsWalkIn) throw new SalesDomainException("The walk-in customer cannot have agreed prices.");
            var item = await Catalog.GetAsync(dto.ProductId) ?? throw new SalesDomainException("Choose a service.");
            if (item.Kind != CatalogItemKind.Service) throw new SalesDomainException($"{item.Code} is not a service. Goods sell at their own price.");
            if (!item.IsActive) throw new SalesDomainException($"{item.Code} is inactive.");
            if (dto.VatCodeId is int vatId && _accounting is not null && !(await ListVatCodesAsync()).Any(t => t.Id == vatId))
                throw new SalesDomainException("The VAT code is not an active output VAT code.");
            var from = dto.ValidFrom.Date;
            if (from == default) throw new SalesDomainException("Give the date the price starts.");

            try
            {
                return await _uow.ExecuteInTransactionAsync(async () =>
                {
                    var timeline = await _uow.CustomerPrices.Query()
                        .Where(p => p.CustomerId == dto.CustomerId && p.ProductId == dto.ProductId && !p.IsDeleted)
                        .OrderBy(p => p.ValidFrom).ToListAsync();
                    if (timeline.LastOrDefault(p => p.ValidFrom > from) is { } later)
                        throw new SalesDomainException($"There is already a price from {later.ValidFrom:dd MMM yyyy}. A new price must start after it.");

                    if (timeline.FirstOrDefault(p => p.ValidFrom == from) is { } sameDay)
                    {
                        sameDay.Set(dto.Price, dto.PriceIncludesVat, dto.VatCodeId, dto.Note, by);
                        await _uow.SaveChangesAsync();
                        return sameDay.Id;
                    }
                    // The price before it now ends the day before.
                    foreach (var open in timeline.Where(p => p.ValidTo is null || p.ValidTo >= from))
                        open.End(from.AddDays(-1), by);
                    var price = CustomerPrice.Create(dto.CustomerId, dto.ProductId, dto.Price, dto.PriceIncludesVat, dto.VatCodeId, from, dto.Note, by);
                    await _uow.CustomerPrices.AddAsync(price);
                    await _uow.SaveChangesAsync();
                    return price.Id;
                });
            }
            catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException?.Message.Contains("IX_", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new SalesDomainException("Someone else changed this price at the same moment. Please try again.");
            }
        }

        public async Task EndCustomerPriceAsync(int priceId, DateTime lastDay)
        {
            if (!_user.HasPermission(SalesPermissions.PriceManage)) throw new SalesDomainException("You do not have permission to do this.");
            var price = await _uow.CustomerPrices.Query().FirstOrDefaultAsync(p => p.Id == priceId && !p.IsDeleted)
                        ?? throw new SalesDomainException("The price was not found.");
            if (price.ValidTo is DateTime end && end < lastDay.Date) throw new SalesDomainException($"This price already ended on {end:dd MMM yyyy}.");
            price.End(lastDay, _user.UserName);
            await _uow.SaveChangesAsync();
        }

        public async Task<LinePrice> PriceAsync(int? customerId, int productId, DateTime date)
        {
            var item = await Catalog.GetAsync(productId) ?? throw new SalesDomainException("The item was not found.");
            if (!item.IsActive) throw new SalesDomainException($"{item.Code} {item.Name} is inactive and cannot be sold.");
            var settings = await _uow.SalesSettings.Query().AsNoTracking().FirstOrDefaultAsync();

            decimal unitPrice;
            bool includesVat;
            int? vatId;
            int? customerPriceId = null;
            if (item.Kind == CatalogItemKind.Service)
            {
                if (customerId is null) throw new SalesDomainException($"{item.Name} is a service: choose the customer first.");
                var day = date.Date;
                var agreed = await _uow.CustomerPrices.Query().AsNoTracking()
                    .Where(p => p.CustomerId == customerId && p.ProductId == productId && !p.IsDeleted
                                && p.ValidFrom <= day && (p.ValidTo == null || p.ValidTo >= day))
                    .OrderByDescending(p => p.ValidFrom).FirstOrDefaultAsync()
                    ?? throw new SalesDomainException($"No price is set for {item.Name} for this customer on {day:dd MMM yyyy}. Set up a price for this customer first.");
                (unitPrice, includesVat, vatId, customerPriceId) = (agreed.Price, agreed.PriceIncludesVat, agreed.VatCodeId ?? item.VatCodeId ?? settings?.DefaultVatCodeId, agreed.Id);
            }
            else
                (unitPrice, includesVat, vatId) = (item.SellingPrice, item.PriceIncludesVat, item.VatCodeId ?? settings?.DefaultVatCodeId);

            if (vatId is null) throw new SalesDomainException("Choose the default VAT code in Sales settings first.");
            if (_accounting is null) throw new SalesDomainException("Accounting is not available, so the VAT rate cannot be found.");
            var code = (await _accounting.ListSalesTaxCodesAsync()).FirstOrDefault(t => t.Id == vatId)
                       ?? throw new SalesDomainException($"The VAT code for {item.Code} is no longer an active output VAT code. Choose another one.");
            return new LinePrice(item.Id, item.Code, item.Name, item.UnitCode, item.Kind, unitPrice, includesVat, code.Id, code.RatePercent,
                item.Kind == CatalogItemKind.Service ? PriceSource.Customer : PriceSource.Product, customerPriceId);
        }
    }
}
