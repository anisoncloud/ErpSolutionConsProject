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
using PiStock = Erp.Modules.PurchaseInventory.Services.SalesStockService;

namespace Erp.Modules.Sales.Tests
{
    /// <summary>
    /// Slice 7: terminals and their devices, sessions with a blind cash count, the POS API's downloads, customer quick-add and sales recorded
    /// once by client sale id, as charged (differences flagged). EF in-memory: no transactions, row versions or unique indexes.
    /// </summary>
    public partial class PosTests
    {
        private const int Vat15 = 3;
        private const string Device = "device-0001";

        private readonly DbContextOptions<AppDbContext> _options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;

        private readonly int _rice, _service, _walkIn, _customer, _warehouse;
        private int _receipt;

        public PosTests()
        {
            using var db = new AppDbContext(_options);
            var unit = new UnitOfMeasure { Code = "PCS", Name = "Piece" };
            var cat = new ProductCategory { Code = "G", Name = "General" };
            // 115 with VAT (100 + 15%).
            var rice = new Product { Code = "RICE", Name = "Rice", Category = cat, UnitOfMeasure = unit, IsStocked = true, SalePrice = 115, PriceIncludesVat = true, PurchasePrice = 60, Barcode = "880001" };
            var service = new Product { Code = "INST", Name = "Installation", Category = cat, UnitOfMeasure = unit, IsStocked = false, IsService = true };
            var warehouse = new Warehouse { Code = "SHOP", Name = "Shop" };
            var walkIn = Customer.CreateWalkIn("seed");
            var customer = Customer.Create("CUS-00001", "Acme", null, "test");
            db.AddRange(rice, service, warehouse, walkIn, customer);
            db.Add(new SalesSettings
            {
                ProductIncomeAccount = "4100", ServiceIncomeAccount = "4200", CostOfSalesAccount = "5100", CashOverShortAccount = "6900", DefaultVatCodeId = Vat15
            });
            db.SaveChanges();
            var stock = new StockBalance { ProductId = rice.Id, WarehouseId = warehouse.Id };
            stock.Receive(10, 60);
            db.Add(stock);
            db.SaveChanges();
            (_rice, _service, _walkIn, _customer, _warehouse) = (rice.Id, service.Id, walkIn.Id, customer.Id, warehouse.Id);
        }

        private PosService Pos(TestUser? user = null)
        {
            var uow = new UnitOfWork(new AppDbContext(_options));
            return new PosService(uow, user ?? new TestUser("cashier"), new PiQuery(uow), new FakeTaxCodes(Vat15), new PiStock(uow), new FakeParties());
        }

        private static async Task Refused(Func<Task> action, string contains)
        {
            var ex = await Assert.ThrowsAsync<SalesDomainException>(action);
            Assert.Contains(contains, ex.Message);
        }

        private async Task<int> TerminalAsync(string code = "T01", string? device = Device)
        {
            var id = await Pos(new TestUser("manager")).SaveTerminalAsync(new PosTerminalEditDto { Code = code, Name = "Counter", WarehouseId = _warehouse, ReceiptPrefix = code });
            if (device is not null) await Pos(new TestUser("manager")).LinkDeviceAsync(device, id);
            return id;
        }

        private async Task<int> OpenAsync(decimal openingFloat = 500) => (await Pos().OpenSessionAsync(Device, new PosOpenSessionDto { OpeningFloat = openingFloat })).Id;

        /// <summary>A line as a till would work it out (per-line VAT).</summary>
        private PosSaleLineInput Line(decimal qty, decimal price = 115, decimal discount = 0, decimal rate = 15, int? product = null, int vatCode = Vat15)
        {
            var r = VatCalculator.Calculate(new[] { new VatLineInput(qty, price, true, rate, discount) }, VatRounding.PerLine).Lines[0];
            return new PosSaleLineInput
            {
                ProductId = product ?? _rice, Quantity = qty, UnitPrice = price, PriceIncludesVat = true, Discount = discount, VatCodeId = vatCode,
                VatRatePercent = rate, Net = r.Net, Vat = r.Vat, Total = r.Total
            };
        }

        private PosSaleInput Sale(int session, IEnumerable<PosSaleLineInput> lines, params (PosPaymentMethod Method, decimal Amount)[] payments)
        {
            var list = lines.ToList();
            return new PosSaleInput
            {
                ClientSaleId = Guid.NewGuid(), ReceiptNumber = $"T01-{++_receipt:000000}", SessionId = session, SoldAt = DateTime.UtcNow, Lines = list,
                Total = list.Sum(l => l.Total), Payments = payments.Select(p => new PosPaymentInput { Method = p.Method, Amount = p.Amount }).ToList()
            };
        }

        private StockBalance Stock()
        {
            using var db = new AppDbContext(_options);
            return db.Set<StockBalance>().Single(b => b.ProductId == _rice);
        }

        [Fact]
        public async Task A_device_is_linked_to_one_terminal_by_a_manager()
        {
            var boot = await Pos(new TestUser("manager")).BootstrapAsync(Device);
            Assert.Null(boot.Terminal);
            Assert.Equal(("1", _walkIn), (boot.ApiVersion, boot.WalkInCustomerId));

            var t1 = await TerminalAsync("T01", null);
            await Refused(() => Pos(new TestUser("manager")).SaveTerminalAsync(new PosTerminalEditDto { Code = "T02", Name = "Second", WarehouseId = _warehouse, ReceiptPrefix = "t01" }),
                "already has this code or receipt prefix");
            Assert.Equal("T01", Assert.Single((await Pos(new TestUser("manager")).BootstrapAsync(Device)).LinkableTerminals).Code);
            Assert.Empty((await Pos(new TestUser("clerk", SalesPermissions.PosTerminalManage)).BootstrapAsync(Device)).LinkableTerminals);
            await Refused(() => Pos(new TestUser("clerk", SalesPermissions.PosTerminalManage)).LinkDeviceAsync(Device, t1), "permission");
            await Refused(() => Pos().BootstrapAsync("bad id!"), "device id");

            await Pos(new TestUser("manager")).LinkDeviceAsync(Device, t1);
            Assert.Equal("T01", (await Pos().BootstrapAsync(Device)).Terminal!.Code);

            var t2 = await TerminalAsync("T02", null);
            await Pos(new TestUser("manager")).LinkDeviceAsync(Device, t2);                    // moved
            Assert.Equal("T02", (await Pos().BootstrapAsync(Device)).Terminal!.Code);
            Assert.Null((await Pos().ListTerminalsAsync()).Single(t => t.Code == "T01").DeviceId);
        }

        [Fact]
        public async Task A_session_closes_with_a_blind_count_against_the_float_and_takings()
        {
            await TerminalAsync();
            await Refused(() => Pos().OpenSessionAsync("other-device-1", new PosOpenSessionDto()), "not linked");
            var session = await OpenAsync(500);
            await Refused(() => OpenAsync(100), "already open");
            Assert.Equal(session, (await Pos().BootstrapAsync(Device)).Session!.Id);

            var cash = await Pos().SubmitSaleAsync(Device, Sale(session, new[] { Line(2) }, (PosPaymentMethod.Cash, 300)));   // 230, change 70
            Assert.Equal((230m, 70m), (cash.Total, cash.Change));
            await Pos().SubmitSaleAsync(Device, Sale(session, new[] { Line(1) }, (PosPaymentMethod.Card, 100), (PosPaymentMethod.Cash, 15)));

            var closed = await Pos().CloseSessionAsync(Device, new PosCloseSessionDto { SessionId = session, Cash = 740, Card = 100, MobileWallet = 0 });
            var byMethod = closed.Counts.ToDictionary(c => c.Method);
            Assert.Equal((745m, 740m, -5m), (byMethod[PosPaymentMethod.Cash].Expected, byMethod[PosPaymentMethod.Cash].Counted, byMethod[PosPaymentMethod.Cash].Difference));
            Assert.Equal((100m, 0m), (byMethod[PosPaymentMethod.Card].Expected, byMethod[PosPaymentMethod.Card].Difference));
            Assert.Equal(("Closed", 2, 345m, -5m), (closed.Status, closed.Sales, closed.SalesTotal, closed.Difference));

            await Refused(() => Pos().SubmitSaleAsync(Device, Sale(session, new[] { Line(1) }, (PosPaymentMethod.Cash, 115))), "not open");
            await Refused(() => Pos().CloseSessionAsync(Device, new PosCloseSessionDto { SessionId = session }), "already closed");
            Assert.Null((await Pos().BootstrapAsync(Device)).Session);
        }

        [Fact]
        public async Task The_same_sale_sent_twice_is_recorded_once()
        {
            await TerminalAsync();
            var session = await OpenAsync();
            var sale = Sale(session, new[] { Line(2) }, (PosPaymentMethod.Cash, 230));
            var first = await Pos().SubmitSaleAsync(Device, sale);
            var again = await Pos().SubmitSaleAsync(Device, sale);
            Assert.StartsWith("POS-", first.Number);
            Assert.Equal(("T01-000001", false, true), (first.ReceiptNumber, first.AlreadyRecorded, again.AlreadyRecorded));
            Assert.Equal((first.Id, first.Number), (again.Id, again.Number));
            Assert.Single(await Pos().ListSalesAsync(null, null, false));
            Assert.Equal((8m, 480m), (Stock().Quantity, Stock().Value));                     // 2 out at 60, once

            var reused = Sale(session, new[] { Line(1) }, (PosPaymentMethod.Cash, 115));
            reused.ReceiptNumber = "T01-000001";
            await Refused(() => Pos().SubmitSaleAsync(Device, reused), "already used");
            reused.ReceiptNumber = "X9-000002";
            await Refused(() => Pos().SubmitSaleAsync(Device, reused), "T01-");

            var d = (await Pos().GetSaleAsync(first.Id))!;
            Assert.Equal((200m, 30m, 230m, 120m), (d.Net, d.Vat, d.Total, d.Lines.Single().Cost));
            Assert.Equal(DateTime.Today, d.StockDate);
        }

        [Fact]
        public async Task Prices_and_vat_are_kept_as_charged_and_differences_flagged()
        {
            await TerminalAsync();
            var session = await OpenAsync();
            var ok = await Pos().SubmitSaleAsync(Device, Sale(session, new[] { Line(1) }, (PosPaymentMethod.Cash, 115)));
            Assert.False(ok.NeedsReview);

            var cheap = await Pos().SubmitSaleAsync(Device, Sale(session, new[] { Line(1, price: 110) }, (PosPaymentMethod.Cash, 110)));
            Assert.True(cheap.NeedsReview);
            var line = (await Pos().GetSaleAsync(cheap.Id))!.Lines.Single();
            Assert.Equal((110m, 110m), (line.UnitPrice, line.Total));                         // kept as charged
            Assert.Contains("price 110.00 charged, 115.00 expected", line.PriceNote);

            var otherRate = await Pos().SubmitSaleAsync(Device, Sale(session, new[] { Line(1, rate: 5, vatCode: Vat15 + 1) }, (PosPaymentMethod.Cash, 115)));
            Assert.Contains("VAT 5% charged, 15% expected", (await Pos().GetSaleAsync(otherRate.Id))!.Lines.Single().PriceNote);
            Assert.Equal(2, (await Pos().ListSalesAsync(null, null, true)).Count);

            var wrong = Line(1);
            wrong.Vat = 10;
            wrong.Net = 105;
            await Refused(() => Pos().SubmitSaleAsync(Device, Sale(session, new[] { wrong }, (PosPaymentMethod.Cash, 115))), "do not match");
            await Refused(() => Pos().SubmitSaleAsync(Device, Sale(session, new[] { Line(1, product: _service) }, (PosPaymentMethod.Cash, 115))), "service");
            await Refused(() => Pos().SubmitSaleAsync(Device, Sale(session, new[] { Line(1, vatCode: 99) }, (PosPaymentMethod.Cash, 115))), "VAT code");

            var discounted = Sale(session, new[] { Line(1, discount: 15) }, (PosPaymentMethod.Cash, 100));     // 13% > 5% limit
            await Refused(() => Pos(new TestUser("cashier", SalesPermissions.PosDiscount)).SubmitSaleAsync(Device, discounted), "discount");
            Assert.Equal(100m, (await Pos().SubmitSaleAsync(Device, discounted)).Total);
        }

        [Fact]
        public async Task Payments_must_cover_the_sale_and_credit_needs_a_named_customer_who_is_then_promoted()
        {
            await TerminalAsync();
            var session = await OpenAsync();
            await Refused(() => Pos().SubmitSaleAsync(Device, Sale(session, new[] { Line(2) }, (PosPaymentMethod.Cash, 200))), "less than the total");
            await Refused(() => Pos().SubmitSaleAsync(Device, Sale(session, new[] { Line(2) }, (PosPaymentMethod.Card, 300))), "cannot be more than the sale total");
            await Refused(() => Pos().SubmitSaleAsync(Device, Sale(session, new[] { Line(2) }, (PosPaymentMethod.Credit, 230))), "walk-in");
            var badTotal = Sale(session, new[] { Line(2) }, (PosPaymentMethod.Cash, 230));
            badTotal.Total = 229;
            await Refused(() => Pos().SubmitSaleAsync(Device, badTotal), "not the sum");

            var credit = Sale(session, new[] { Line(2) }, (PosPaymentMethod.Cash, 30), (PosPaymentMethod.Credit, 200));
            credit.CustomerId = _customer;
            var r = await Pos().SubmitSaleAsync(Device, credit);
            var sale = (await Pos().GetSaleAsync(r.Id))!;
            Assert.Equal(("Acme", 0m), (sale.Customer, sale.Change));
            using var db = new AppDbContext(_options);
            Assert.Equal(100 + _customer, db.Set<Customer>().Single(c => c.Id == _customer).AccountingPartyId);   // promoted
            Assert.Equal(100 + _customer, db.Set<PosSale>().Single().AccountingPartyId);
        }

        [Fact]
        public async Task Customers_added_at_the_till_are_found_by_client_id_and_checked_by_phone()
        {
            await TerminalAsync();
            var clientId = Guid.NewGuid();
            await Refused(() => Pos().QuickAddCustomerAsync(new PosQuickAddDto { ClientId = clientId, Name = "Rahim" }), "phone");
            var added = (await Pos().QuickAddCustomerAsync(new PosQuickAddDto { ClientId = clientId, Name = "Rahim", Phone = "01711-000001" })).Customer!;
            Assert.StartsWith("CUS-", added.Code);
            Assert.Equal((clientId, true), (added.ClientId, added.IsProspect));
            Assert.Equal(added.Id, (await Pos().QuickAddCustomerAsync(new PosQuickAddDto { ClientId = clientId, Name = "Rahim", Phone = "01711-000001" })).Customer!.Id);

            var same = await Pos().QuickAddCustomerAsync(new PosQuickAddDto { ClientId = Guid.NewGuid(), Name = "Karim", Phone = "01711 000 001" });
            Assert.Null(same.Customer);
            Assert.Equal(added.Id, Assert.Single(same.SamePhone).Id);
            Assert.NotNull((await Pos().QuickAddCustomerAsync(new PosQuickAddDto { ClientId = Guid.NewGuid(), Name = "Karim", Phone = "01711000001", AllowDuplicatePhone = true })).Customer);
            await Refused(() => Pos(new TestUser("cashier", SalesPermissions.PosCustomerCreate)).QuickAddCustomerAsync(new PosQuickAddDto { ClientId = Guid.NewGuid(), Name = "X", Phone = "1" }), "permission");

            // A sale can name the customer by the client id the till gave it.
            var session = await OpenAsync();
            var sale = Sale(session, new[] { Line(1) }, (PosPaymentMethod.Credit, 115));
            sale.CustomerClientId = clientId;
            var r = await Pos().SubmitSaleAsync(Device, sale);
            Assert.Equal("Rahim", (await Pos().GetSaleAsync(r.Id))!.Customer);
        }

        [Fact]
        public async Task Products_and_customers_come_down_with_changed_since()
        {
            var all = await Pos().ProductsAsync(null);
            var rice = all.Items.Single(p => p.Code == "RICE");
            Assert.Equal((115m, true, (int?)Vat15, (decimal?)15m, "880001"), (rice.Price, rice.PriceIncludesVat, rice.VatCodeId, rice.VatRatePercent, rice.Barcode));
            Assert.False(all.More);
            Assert.Empty((await Pos().ProductsAsync(all.NextSince)).Items);
            var page = await Pos().ProductsAsync(null, 1);
            Assert.True(page.More);

            var customers = await Pos().CustomersAsync(null);
            Assert.Equal(2, customers.Items.Count);
            Assert.Contains(customers.Items, c => c.IsWalkIn);
            Assert.Empty((await Pos().CustomersAsync(customers.NextSince)).Items);
            await Pos().QuickAddCustomerAsync(new PosQuickAddDto { ClientId = Guid.NewGuid(), Name = "New", Phone = "01800000000" });
            Assert.Equal("New", Assert.Single((await Pos().CustomersAsync(customers.NextSince)).Items).Name);

            Assert.Equal(new[] { 15m, 5m }, (await Pos().VatCodesAsync()).Select(v => v.RatePercent));
            await Refused(() => Pos(new TestUser("viewer", SalesPermissions.PosSell)).ProductsAsync(null), "permission");
        }
    }
}
