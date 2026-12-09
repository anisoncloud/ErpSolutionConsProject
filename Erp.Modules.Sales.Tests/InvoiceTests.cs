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
    /// Slice 5b: invoices from delivered goods and ordered services, at the order's prices and VAT; posting promotes the customer; the
    /// invoice goes to Accounting with VAT as charged; the credit check counts unpaid invoices. EF in-memory: no transactions.
    /// </summary>
    public class InvoiceTests
    {
        private const int Vat15 = 3;
        private static readonly DateTime Today = DateTime.Today;

        private readonly DbContextOptions<AppDbContext> _options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;

        private readonly int _rice, _oil, _service, _customer, _warehouse;
        private readonly FakeAccounting _accounting = new();

        public InvoiceTests()
        {
            using var db = new AppDbContext(_options);
            var unit = new UnitOfMeasure { Code = "PCS", Name = "Piece" };
            var cat = new ProductCategory { Code = "G", Name = "General" };
            var rice = new Product { Code = "RICE", Name = "Rice", Category = cat, UnitOfMeasure = unit, IsStocked = true, SalePrice = 100, PurchasePrice = 60 };
            var oil = new Product { Code = "OIL", Name = "Oil", Category = cat, UnitOfMeasure = unit, IsStocked = true, SalePrice = 200, PurchasePrice = 150 };
            var service = new Product { Code = "INST", Name = "Installation", Category = cat, UnitOfMeasure = unit, IsStocked = false, IsService = true };
            var warehouse = new Warehouse { Code = "MAIN", Name = "Main" };
            var customer = Customer.Create("CUS-00001", "Acme", null, "test");
            customer.SetDetails("CUS-00001", "Acme", null, null, null, null, null, 0, 30, null, "test");
            db.AddRange(rice, oil, service, warehouse, customer);
            db.Add(new SalesSettings
            {
                ProductIncomeAccount = "4100", ServiceIncomeAccount = "4200", CostOfSalesAccount = "5100", CashOverShortAccount = "6900", DefaultVatCodeId = Vat15
            });
            db.Add(new PostingSettings { InventoryAccount = "1300" });
            db.SaveChanges();
            db.Add(CustomerPrice.Create(customer.Id, service.Id, 500, false, null, Today.AddDays(-1), null, "test"));
            db.SaveChanges();
            (_rice, _oil, _service, _customer, _warehouse) = (rice.Id, oil.Id, service.Id, customer.Id, warehouse.Id);
        }

        private UnitOfWork Uow() => new(new AppDbContext(_options));

        private SalesOrderService Orders(TestUser? user = null)
        {
            var uow = Uow();
            user ??= new TestUser("maker");
            return new SalesOrderService(uow, user, new PricingService(uow, user, new PiQuery(uow), new FakeTaxCodes(Vat15)));
        }

        private DeliveryService Deliveries() { var uow = Uow(); return new DeliveryService(uow, new TestUser("store"), new PiStock(uow)); }

        private SalesInvoiceService Invoices(TestUser? user = null) => new(Uow(), user ?? new TestUser("billing"), new FakeParties());

        private SalesPostingService Posting() { var uow = Uow(); return new SalesPostingService(uow, new TestUser("accountant"), _accounting, new PiStock(uow)); }

        private static async Task Refused(Func<Task> action, string contains)
        {
            var ex = await Assert.ThrowsAsync<SalesDomainException>(action);
            Assert.Contains(contains, ex.Message);
        }

        /// <summary>An approved order: 6 rice (100), 3 oil (200) and one installation (500), all at VAT 15%. Net 1,700.</summary>
        private async Task<int> ApprovedOrderAsync(decimal riceDiscount = 0, decimal? vatRate = null, decimal? vatAmount = null)
        {
            var id = await Orders().SaveAsync(new SalesOrderEditDto
            {
                CustomerId = _customer,
                VatOverrideRate = vatRate, VatOverrideAmount = vatAmount, VatOverrideReason = vatRate is null && vatAmount is null ? null : "Agreed with the customer",
                Lines =
                {
                    new DocumentLineEditDto { ProductId = _rice, Quantity = 6, Discount = riceDiscount },
                    new DocumentLineEditDto { ProductId = _oil, Quantity = 3 },
                    new DocumentLineEditDto { ProductId = _service, Quantity = 1 }
                }
            });
            await Orders().SubmitAsync(id);
            await Orders(new TestUser("checker")).ApproveAsync(id);
            return id;
        }

        private async Task DeliverAsync(int orderId, decimal rice, decimal oil)
        {
            var form = await Deliveries().NewForOrderAsync(orderId);
            form.WarehouseId = _warehouse;
            foreach (var l in form.Lines) l.Quantity = l.ProductCode == "RICE" ? rice : oil;
            await Deliveries().PostAsync(await Deliveries().SaveAsync(form));
        }

        /// <summary>An invoice for the given quantities by item code (others left out); posted unless told not to.</summary>
        private async Task<int> InvoiceAsync(int orderId, bool post = true, params (string Code, decimal Quantity)[] quantities)
        {
            var form = await Invoices().NewForOrderAsync(orderId);
            if (quantities.Length > 0)
                foreach (var l in form.Lines) l.Quantity = quantities.FirstOrDefault(q => q.Code == l.ProductCode).Quantity;
            var id = await Invoices().SaveAsync(form);
            if (post) await Invoices().PostAsync(id);
            return id;
        }

        private SalesInvoice Stored(int id)
        {
            using var db = new AppDbContext(_options);
            return db.Set<SalesInvoice>().Include(i => i.Lines).Include(i => i.VatLines).Single(i => i.Id == id);
        }

        [Fact]
        public async Task A_new_invoice_offers_delivered_goods_and_ordered_services_only()
        {
            var order = await ApprovedOrderAsync();
            var form = await Invoices().NewForOrderAsync(order);
            Assert.Equal(new[] { ("INST", 1m) }, form.Lines.Select(l => (l.ProductCode, l.Quantity)));   // nothing delivered yet

            await DeliverAsync(order, rice: 4, oil: 0);
            form = await Invoices().NewForOrderAsync(order);
            Assert.Equal(new[] { ("RICE", 4m), ("INST", 1m) }, form.Lines.Select(l => (l.ProductCode, l.Quantity)));
            Assert.Equal((6m, 4m, 0m), (form.Lines[0].Ordered, form.Lines[0].Delivered, form.Lines[0].Invoiced));
        }

        [Fact]
        public async Task Posting_counts_on_the_order_promotes_the_customer_and_fixes_the_due_date()
        {
            var order = await ApprovedOrderAsync();
            await DeliverAsync(order, rice: 4, oil: 0);
            var id = await InvoiceAsync(order);

            var i = (await Invoices().GetAsync(id))!;
            Assert.StartsWith("INV-", i.Number);
            Assert.Equal(("Posted", 900m, 135m, 1035m), (i.Status, i.Net, i.Vat, i.Total));
            Assert.Equal(Today.AddDays(30), i.DueDate);
            Assert.Equal(100 + _customer, Stored(id).AccountingPartyId);
            var o = (await Orders().GetAsync(order))!;
            Assert.Equal(new[] { 4m, 0m, 1m }, o.Lines.Select(l => l.InvoicedQuantity));

            // Nothing more to invoice until more is delivered; an invoiced delivery can no longer be reversed.
            Assert.False(await Invoices().CanInvoiceAsync(order));
            await Refused(() => Invoices().NewForOrderAsync(order), "not invoiced");
            await DeliverAsync(order, rice: 2, oil: 0);
            Assert.True(await Invoices().CanInvoiceAsync(order));
            Assert.Single(await Invoices().ListForOrderAsync(order));
        }

        [Fact]
        public async Task More_than_delivered_is_refused_and_a_second_draft_cannot_take_the_same_quantity()
        {
            var order = await ApprovedOrderAsync();
            await DeliverAsync(order, rice: 4, oil: 0);
            await Refused(() => InvoiceAsync(order, false, ("RICE", 5)), "delivered and not invoiced");
            // Oil is not delivered at all, so it is not offered; asking for it anyway is refused.
            var oilLine = (await Orders().GetAsync(order))!.Lines.Single(l => l.ProductId == _oil).Id;
            await Refused(() => Invoices().SaveAsync(new InvoiceEditDto { SalesOrderId = order, Lines = { new InvoiceLineEditDto { SalesOrderLineId = oilLine, Quantity = 1 } } }),
                "delivered and not invoiced");

            var first = await InvoiceAsync(order, false, ("RICE", 4));
            var second = await InvoiceAsync(order, false, ("RICE", 4));
            await Invoices().PostAsync(first);
            await Refused(() => Invoices().PostAsync(second), "delivered and not invoiced");
        }

        [Fact]
        public async Task A_part_of_a_line_takes_its_share_of_the_discount_and_the_parts_add_up()
        {
            var order = await ApprovedOrderAsync(riceDiscount: 10);
            await DeliverAsync(order, rice: 6, oil: 0);
            var a = await InvoiceAsync(order, true, ("RICE", 4));
            var b = await InvoiceAsync(order, true, ("RICE", 2));
            var (la, lb) = (Stored(a).Lines.Single(), Stored(b).Lines.Single());
            Assert.Equal((6.67m, 393.33m), (la.Discount, la.Net));
            Assert.Equal((3.33m, 196.67m), (lb.Discount, lb.Net));
            Assert.Equal(590m, la.Net + lb.Net);
        }

        [Fact]
        public async Task A_typed_vat_amount_on_the_order_is_shared_and_the_last_invoice_takes_the_rest()
        {
            var order = await ApprovedOrderAsync(vatAmount: 100);
            await DeliverAsync(order, rice: 6, oil: 0);
            var a = Stored(await InvoiceAsync(order));                  // 1,100 of 1,700 net
            Assert.Equal((1100m, 64.71m, 165m, true), (a.Net, a.Vat, a.CalculatedVat, a.VatOverridden));
            Assert.Equal("Agreed with the customer", a.VatOverrideReason);
            Assert.Equal("maker", a.VatOverrideBy);                    // who set it on the order
            Assert.Equal(64.71m, Assert.Single(a.VatLines).Amount);

            await DeliverAsync(order, rice: 0, oil: 3);
            var b = Stored(await InvoiceAsync(order));
            Assert.Equal((600m, 35.29m), (b.Net, b.Vat));
            Assert.Equal(100m, a.Vat + b.Vat);
        }

        [Fact]
        public async Task A_custom_rate_on_the_order_applies_to_every_invoice()
        {
            var order = await ApprovedOrderAsync(vatRate: 5);
            var i = Stored(await InvoiceAsync(order));                  // the installation only
            Assert.Equal((500m, 25m), (i.Net, i.Vat));
            var v = Assert.Single(i.VatLines);
            Assert.Equal((Vat15, 5m, 500m, 25m), (v.VatCodeId, v.RatePercent, v.Base, v.Amount));
        }

        [Fact]
        public async Task The_invoice_goes_to_accounting_once_with_income_by_account_and_vat_as_charged()
        {
            var order = await ApprovedOrderAsync();
            await DeliverAsync(order, rice: 4, oil: 0);
            var id = await InvoiceAsync(order);

            var row = Assert.Single(await Posting().ListAsync(true), r => r.Key == "INV:" + id);
            Assert.Equal((1035m, "Invoice"), (row.Amount, row.Controller));
            await Posting().SendAsync(row.Key);
            await Posting().SendAsync(row.Key);
            var sent = Assert.Single(_accounting.Invoices);
            Assert.Equal(("Sales", 100 + _customer, Today.AddDays(30)), (sent.SourceModule, sent.CustomerPartyId, sent.DueDate));
            Assert.Equal(new[] { ("4100", 400m, Vat15), ("4200", 500m, Vat15) }, sent.Lines.Select(l => (l.AccountCode, l.NetAmount, l.VatCodeId)));
            var vat = Assert.Single(sent.Vat);
            Assert.Equal((Vat15, 900m, 135m, 15m), (vat.VatCodeId, vat.Base, vat.Amount, vat.RatePercent));
            Assert.DoesNotContain(await Posting().ListAsync(true), r => r.Key == "INV:" + id);
        }

        [Fact]
        public async Task A_draft_can_be_cancelled_and_posting_needs_the_permission()
        {
            var order = await ApprovedOrderAsync();
            var id = await InvoiceAsync(order, post: false);
            await Refused(() => Invoices(new TestUser("clerk", SalesPermissions.InvoicePost)).PostAsync(id), "permission");
            await Refused(() => Invoices(new TestUser("clerk", SalesPermissions.InvoiceManage)).SaveAsync(new InvoiceEditDto { SalesOrderId = order }), "permission");
            await Invoices().CancelAsync(id, "Billed by mistake");
            await Refused(() => Invoices().PostAsync(id), "Only a draft");
            Assert.Equal("Cancelled", (await Invoices().GetAsync(id))!.Status);
            Assert.Empty(await Posting().ListAsync(true));
        }

        [Fact]
        public async Task The_credit_check_counts_unpaid_invoices_and_only_the_rest_of_open_orders()
        {
            using (var db = new AppDbContext(_options))
            {
                db.Set<Customer>().Single().SetDetails("CUS-00001", "Acme", null, null, null, null, null, 2000, 30, null, "test");
                db.SaveChanges();
            }
            var order = await ApprovedOrderAsync();                     // 1,955 of 2,000
            await DeliverAsync(order, rice: 4, oil: 0);
            await InvoiceAsync(order);                                  // 1,035 unpaid, 920 still to invoice

            var next = await Orders().SaveAsync(new SalesOrderEditDto { CustomerId = _customer, Lines = { new DocumentLineEditDto { ProductId = _rice, Quantity = 1 } } });
            await Orders().SubmitAsync(next);
            var ex = await Assert.ThrowsAsync<SalesDomainException>(() => Orders(new TestUser("checker")).ApproveAsync(next));
            Assert.Contains("unpaid invoices less advances and credits are 1,035.00, open orders not invoiced yet 920.00, and this order is 115.00", ex.Message);
        }

        [Fact]
        public void The_calculator_refuses_lines_not_on_the_order()
        {
            var order = (SalesOrder)Activator.CreateInstance(typeof(SalesOrder), true)!;
            Assert.Throws<SalesDomainException>(() => InvoiceCalculator.Calculate(order, new Dictionary<int, decimal>(), (0, 0)));
        }
    }
}
