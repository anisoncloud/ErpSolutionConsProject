using Erp.Core.Contracts.Accounting;
using Erp.Core.Contracts.Inventory;
using Erp.Infrastructure.Data;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Security;
using Erp.Modules.Sales.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;
using PiQuery = Erp.Modules.PurchaseInventory.Services.ProductCatalogQuery;

namespace Erp.Modules.Sales.Tests
{
    /// <summary>Slice 3: prices and VAT codes, with Purchase &amp; Inventory's real catalog query and a fake Accounting gateway.</summary>
    public class PricingTests
    {
        private const int Vat15 = 3, Vat5 = 5;
        private static readonly DateTime Today = DateTime.Today;

        private readonly DbContextOptions<AppDbContext> _options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;

        private readonly int _goods, _reducedGoods, _service, _oldService, _looseGoods, _customer, _walkIn;

        public PricingTests()
        {
            using var db = new AppDbContext(_options);
            var unit = new UnitOfMeasure { Code = "PCS", Name = "Piece" };
            var hour = new UnitOfMeasure { Code = "HR", Name = "Hour" };
            var cat = new ProductCategory { Code = "G", Name = "General" };
            Product P(string code, string name, bool stocked, bool service, decimal price, bool incl = false, int? vat = null, bool active = true, string? barcode = null) =>
                new() { Code = code, Name = name, Category = cat, UnitOfMeasure = service ? hour : unit, IsStocked = stocked, IsService = service,
                        SalePrice = price, PriceIncludesVat = incl, SalesVatCodeId = vat, IsActive = active, Barcode = barcode };
            var goods = P("TEA", "Tea 500g", true, false, 115, incl: true, barcode: "8901");
            var reduced = P("RICE", "Rice 5kg", true, false, 500, vat: Vat5);
            var service = P("INST", "Installation", false, true, 999);
            var old = P("OLD", "Old service", false, true, 10, active: false);
            var loose = P("BAG", "Carry bag", false, false, 5, incl: true);
            var customer = Customer.Create("CUS-00001", "Acme", null, "test");
            var walkIn = Customer.CreateWalkIn("seed");
            db.AddRange(goods, reduced, service, old, loose, customer, walkIn);
            db.Add(new SalesSettings { DefaultVatCodeId = Vat15 });
            db.SaveChanges();
            (_goods, _reducedGoods, _service, _oldService, _looseGoods, _customer, _walkIn) = (goods.Id, reduced.Id, service.Id, old.Id, loose.Id, customer.Id, walkIn.Id);
        }

        private UnitOfWork Uow() => new(new AppDbContext(_options));

        private PricingService Pricing(TestUser? user = null, bool accounting = true) =>
            new(Uow(), user ?? new TestUser("pricer"), new PiQuery(Uow()), accounting ? new FakeGateway() : null);

        private CustomerPriceEditDto Price(decimal price, DateTime from, bool incl = false, int? vat = null) =>
            new() { CustomerId = _customer, ProductId = _service, Price = price, ValidFrom = from, PriceIncludesVat = incl, VatCodeId = vat };

        private static async Task Refused(Func<Task> action, string contains)
        {
            var ex = await Assert.ThrowsAsync<SalesDomainException>(action);
            Assert.Contains(contains, ex.Message);
        }

        [Fact]
        public async Task Goods_sell_at_their_own_price_with_the_default_vat_code()
        {
            var p = await Pricing().PriceAsync(_customer, _goods, Today);
            Assert.Equal((115m, true, Vat15, 15m, PriceSource.Product), (p.UnitPrice, p.PriceIncludesVat, p.VatCodeId, p.VatRatePercent, p.Source));
            // The same for the walk-in customer, or no customer at all.
            Assert.Equal(115m, (await Pricing().PriceAsync(null, _goods, Today)).UnitPrice);
            Assert.Equal(CatalogItemKind.NonStock, (await Pricing().PriceAsync(_walkIn, _looseGoods, Today)).Kind);
        }

        [Fact]
        public async Task A_product_vat_code_wins_over_the_default()
        {
            var p = await Pricing().PriceAsync(_customer, _reducedGoods, Today);
            Assert.Equal((Vat5, 5m, false), (p.VatCodeId, p.VatRatePercent, p.PriceIncludesVat));
        }

        [Fact]
        public async Task A_service_needs_a_customer_and_a_price_agreed_with_it()
        {
            await Refused(() => Pricing().PriceAsync(null, _service, Today), "choose the customer first");
            await Refused(() => Pricing().PriceAsync(_customer, _service, Today), "Set up a price for this customer first");

            var id = await Pricing().SetCustomerPriceAsync(Price(1500, Today, incl: true, vat: Vat5));
            var p = await Pricing().PriceAsync(_customer, _service, Today);
            Assert.Equal((1500m, true, Vat5, PriceSource.Customer, (int?)id), (p.UnitPrice, p.PriceIncludesVat, p.VatCodeId, p.Source, p.CustomerPriceId));
        }

        [Fact]
        public async Task A_new_price_ends_the_one_before_and_dates_pick_the_right_one()
        {
            var d1 = Today.AddDays(-30);
            var d2 = Today.AddDays(-10);
            await Pricing().SetCustomerPriceAsync(Price(100, d1));
            await Pricing().SetCustomerPriceAsync(Price(120, d2));

            Assert.Equal(100m, (await Pricing().PriceAsync(_customer, _service, d2.AddDays(-1))).UnitPrice);
            Assert.Equal(120m, (await Pricing().PriceAsync(_customer, _service, Today)).UnitPrice);
            await Refused(() => Pricing().PriceAsync(_customer, _service, d1.AddDays(-1)), "No price is set");

            var history = await Pricing().ListCustomerPricesAsync(_customer, includeHistory: true);
            Assert.Equal(2, history.Count);
            Assert.Equal(d2.AddDays(-1), history.Single(h => h.Price == 100).ValidTo);
            var current = Assert.Single(await Pricing().ListCustomerPricesAsync(_customer, includeHistory: false));
            Assert.True(current.IsCurrent);
            Assert.Equal("INST", current.ProductCode);
        }

        [Fact]
        public async Task The_same_start_date_corrects_the_price_and_an_earlier_start_is_refused()
        {
            await Pricing().SetCustomerPriceAsync(Price(100, Today));
            await Pricing().SetCustomerPriceAsync(Price(110, Today));
            Assert.Single(await Pricing().ListCustomerPricesAsync(_customer, true));
            Assert.Equal(110m, (await Pricing().PriceAsync(_customer, _service, Today)).UnitPrice);

            await Refused(() => Pricing().SetCustomerPriceAsync(Price(90, Today.AddDays(-1))), "must start after it");
        }

        [Fact]
        public async Task An_ended_price_no_longer_applies()
        {
            var id = await Pricing().SetCustomerPriceAsync(Price(100, Today.AddDays(-5)));
            await Pricing().EndCustomerPriceAsync(id, Today.AddDays(-1));
            await Refused(() => Pricing().PriceAsync(_customer, _service, Today), "No price is set");
            Assert.Equal(100m, (await Pricing().PriceAsync(_customer, _service, Today.AddDays(-2))).UnitPrice);
            await Refused(() => Pricing().EndCustomerPriceAsync(id, Today), "already ended");
            await Refused(() => Pricing().EndCustomerPriceAsync(id, Today.AddDays(-9)), "before it starts");
        }

        [Fact]
        public async Task Customer_prices_are_for_active_services_of_named_customers_only()
        {
            await Refused(() => Pricing().SetCustomerPriceAsync(new CustomerPriceEditDto { CustomerId = _customer, ProductId = _goods, Price = 1 }), "not a service");
            await Refused(() => Pricing().SetCustomerPriceAsync(new CustomerPriceEditDto { CustomerId = _customer, ProductId = _oldService, Price = 1 }), "inactive");
            await Refused(() => Pricing().SetCustomerPriceAsync(new CustomerPriceEditDto { CustomerId = _walkIn, ProductId = _service, Price = 1 }), "walk-in");
            await Refused(() => Pricing().SetCustomerPriceAsync(Price(-1, Today)), "cannot be negative");
            await Refused(() => Pricing().SetCustomerPriceAsync(Price(1, Today, vat: 99)), "not an active output VAT code");
            await Refused(() => Pricing(new TestUser("clerk", SalesPermissions.PriceManage)).SetCustomerPriceAsync(Price(1, Today)), "permission");
        }

        [Fact]
        public async Task Inactive_items_and_a_missing_default_vat_code_are_refused()
        {
            await Refused(() => Pricing().PriceAsync(_customer, _oldService, Today), "inactive");
            using (var db = new AppDbContext(_options))
            {
                db.Set<SalesSettings>().Single().DefaultVatCodeId = null;
                db.SaveChanges();
            }
            await Refused(() => Pricing().PriceAsync(_customer, _goods, Today), "default VAT code");
            Assert.Equal(Vat5, (await Pricing().PriceAsync(_customer, _reducedGoods, Today)).VatCodeId);   // has its own
            await Refused(() => Pricing(accounting: false).PriceAsync(_customer, _reducedGoods, Today), "Accounting is not available");
        }

        [Fact]
        public async Task The_catalog_query_finds_by_barcode_kind_and_change_time()
        {
            var query = new PiQuery(Uow());
            Assert.Equal(_goods, (await query.FindByBarcodeAsync(" 8901 "))!.Id);
            Assert.Null(await query.FindByBarcodeAsync("nope"));
            Assert.Equal(new[] { "INST" }, (await query.SearchAsync(null, CatalogItemKind.Service, true, 50)).Select(i => i.Code));
            Assert.Equal(2, (await query.SearchAsync(null, CatalogItemKind.Service, false, 50)).Count);
            Assert.Equal(new[] { "RICE", "TEA" }, (await query.SearchAsync(null, CatalogItemKind.Stock, true, 50)).Select(i => i.Code));
            Assert.Equal("HR", (await query.GetAsync(_service))!.UnitCode);

            var all = await query.ListChangedSinceAsync(null, 100);
            Assert.Equal(5, all.Count);
            using (var db = new AppDbContext(_options))
            {
                var rice = db.Set<Product>().Single(p => p.Id == _reducedGoods);
                rice.SalePrice = 520;
                rice.UpdatedAt = DateTime.UtcNow.AddMinutes(1);
                db.SaveChanges();
            }
            var changed = await query.ListChangedSinceAsync(all.Max(i => i.ChangedAt), 100);
            Assert.Equal(520m, Assert.Single(changed).SellingPrice);
        }

        private class FakeGateway : ISalesAccountingGateway
        {
            public Task<IReadOnlyList<PostingAccountDto>> ListPostingAccountsAsync() =>
                Task.FromResult<IReadOnlyList<PostingAccountDto>>(Array.Empty<PostingAccountDto>());

            public Task<IReadOnlyList<SalesTaxCodeDto>> ListSalesTaxCodesAsync() =>
                Task.FromResult<IReadOnlyList<SalesTaxCodeDto>>(new[] { new SalesTaxCodeDto(Vat15, "VAT15", "VAT 15%", 15), new SalesTaxCodeDto(Vat5, "VAT5", "VAT 5%", 5) });
        }
    }
}
