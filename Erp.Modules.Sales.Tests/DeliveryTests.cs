using Erp.Core.Contracts.Accounting;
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
    /// Slice 5a: deliveries against approved orders through Purchase &amp; Inventory's real stock service (below zero allowed), and the
    /// cost-of-sales entries for Accounting. EF in-memory: no transactions, row versions or unique indexes.
    /// </summary>
    public class DeliveryTests
    {
        private const int Vat15 = 3;
        private static readonly DateTime Today = DateTime.Today;

        private readonly DbContextOptions<AppDbContext> _options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;

        private readonly int _goods, _other, _service, _customer, _warehouse;
        private readonly FakeAccounting _accounting = new();

        public DeliveryTests()
        {
            using var db = new AppDbContext(_options);
            var unit = new UnitOfMeasure { Code = "PCS", Name = "Piece" };
            var cat = new ProductCategory { Code = "G", Name = "General" };
            var goods = new Product { Code = "RICE", Name = "Rice", Category = cat, UnitOfMeasure = unit, IsStocked = true, SalePrice = 100, PurchasePrice = 60 };
            var other = new Product { Code = "OIL", Name = "Oil", Category = cat, UnitOfMeasure = unit, IsStocked = true, SalePrice = 200, PurchasePrice = 150 };
            var service = new Product { Code = "INST", Name = "Installation", Category = cat, UnitOfMeasure = unit, IsStocked = false, IsService = true };
            var warehouse = new Warehouse { Code = "MAIN", Name = "Main" };
            var customer = Customer.Create("CUS-00001", "Acme", null, "test");
            db.AddRange(goods, other, service, warehouse, customer);
            db.Add(new SalesSettings
            {
                ProductIncomeAccount = "4100", ServiceIncomeAccount = "4200", CostOfSalesAccount = "5100", CashOverShortAccount = "6900", DefaultVatCodeId = Vat15
            });
            db.Add(new PostingSettings { InventoryAccount = "1300" });
            db.SaveChanges();
            // 10 rice at 60 in stock; no oil.
            var balance = new StockBalance { ProductId = goods.Id, WarehouseId = warehouse.Id };
            balance.Receive(10, 60);
            db.Add(balance);
            db.Add(CustomerPrice.Create(customer.Id, service.Id, 500, false, null, Today.AddDays(-1), null, "test"));
            db.SaveChanges();
            (_goods, _other, _service, _customer, _warehouse) = (goods.Id, other.Id, service.Id, customer.Id, warehouse.Id);
        }

        private UnitOfWork Uow() => new(new AppDbContext(_options));

        private SalesOrderService Orders(TestUser? user = null)
        {
            var uow = Uow();
            user ??= new TestUser("maker");
            return new SalesOrderService(uow, user, new PricingService(uow, user, new PiQuery(uow), new FakeTaxCodes(Vat15)));
        }

        private DeliveryService Deliveries(TestUser? user = null)
        {
            var uow = Uow();
            return new DeliveryService(uow, user ?? new TestUser("store"), new PiStock(uow));
        }

        private SalesPostingService Posting(TestUser? user = null, bool stock = true)
        {
            var uow = Uow();
            return new SalesPostingService(uow, user ?? new TestUser("accountant"), _accounting, stock ? new PiStock(uow) : null);
        }

        private static async Task Refused(Func<Task> action, string contains)
        {
            var ex = await Assert.ThrowsAsync<SalesDomainException>(action);
            Assert.Contains(contains, ex.Message);
        }

        /// <summary>An approved order: 6 rice, 3 oil and one installation.</summary>
        private async Task<int> ApprovedOrderAsync(decimal rice = 6, decimal oil = 3)
        {
            var id = await Orders().SaveAsync(new SalesOrderEditDto
            {
                CustomerId = _customer,
                Lines =
                {
                    new DocumentLineEditDto { ProductId = _goods, Quantity = rice },
                    new DocumentLineEditDto { ProductId = _other, Quantity = oil },
                    new DocumentLineEditDto { ProductId = _service, Quantity = 1 }
                }
            });
            await Orders().SubmitAsync(id);
            await Orders(new TestUser("checker")).ApproveAsync(id);
            return id;
        }

        /// <summary>A draft delivery of the given quantities (rice, oil), then posted.</summary>
        private async Task<int> DeliverAsync(int orderId, decimal rice, decimal oil, bool post = true)
        {
            var form = await Deliveries().NewForOrderAsync(orderId);
            form.WarehouseId = _warehouse;
            foreach (var l in form.Lines) l.Quantity = l.ProductCode == "RICE" ? rice : oil;
            var id = await Deliveries().SaveAsync(form);
            if (post) await Deliveries().PostAsync(id);
            return id;
        }

        private (decimal Quantity, decimal Value) Held(int productId)
        {
            using var db = new AppDbContext(_options);
            var b = db.Set<StockBalance>().SingleOrDefault(x => x.ProductId == productId);
            return b is null ? (0, 0) : (b.Quantity, b.Value);
        }

        [Fact]
        public async Task A_new_delivery_offers_the_goods_still_to_deliver_and_never_the_service()
        {
            var order = await ApprovedOrderAsync();
            var form = await Deliveries().NewForOrderAsync(order);
            Assert.Equal(new[] { "RICE", "OIL" }, form.Lines.Select(l => l.ProductCode));
            Assert.Equal(new[] { 6m, 3m }, form.Lines.Select(l => l.Quantity));
            Assert.Equal(_warehouse, form.WarehouseId);   // the only warehouse is chosen
            Assert.Equal(10m, form.Lines[0].InStock);
        }

        [Fact]
        public async Task Posting_takes_stock_out_records_cost_and_moves_the_order_on()
        {
            var order = await ApprovedOrderAsync();
            var id = await DeliverAsync(order, rice: 4, oil: 0);
            var d = (await Deliveries().GetAsync(id))!;
            Assert.StartsWith("DN-", d.Number);
            Assert.Equal(("Posted", Today, 240m), (d.Status, d.StockDate, d.TotalCost));
            Assert.Equal((6m, 360m), Held(_goods));
            var o = (await Orders().GetAsync(order))!;
            Assert.Equal("Partly delivered", o.Status);
            Assert.Equal(4m, o.Lines.Single(l => l.ProductId == _goods).DeliveredQuantity);

            // The rest, including oil that is not in stock: it goes below zero at its purchase price.
            await DeliverAsync(order, rice: 2, oil: 3);
            Assert.Equal((-3m, -450m), Held(_other));
            Assert.Equal("Delivered", (await Orders().GetAsync(order))!.Status);
            await Refused(() => Deliveries().NewForOrderAsync(order), "fully delivered");
        }

        [Fact]
        public async Task More_than_ordered_or_an_unapproved_order_is_refused()
        {
            var order = await ApprovedOrderAsync();
            await Refused(() => DeliverAsync(order, rice: 7, oil: 0, post: false), "still to deliver");

            // Two drafts for the same goods: the second cannot be posted once the first took the quantity.
            var first = await DeliverAsync(order, rice: 6, oil: 0, post: false);
            var second = await DeliverAsync(order, rice: 6, oil: 0, post: false);
            await Deliveries().PostAsync(first);
            await Refused(() => Deliveries().PostAsync(second), "still to deliver");
            Assert.Equal((4m, 240m), Held(_goods));

            var draftOrder = await Orders().SaveAsync(new SalesOrderEditDto { CustomerId = _customer, Lines = { new DocumentLineEditDto { ProductId = _goods, Quantity = 1 } } });
            await Refused(() => Deliveries().NewForOrderAsync(draftOrder), "approved order");
        }

        [Fact]
        public async Task Reversing_puts_the_goods_back_at_the_same_cost_and_reopens_the_order()
        {
            var order = await ApprovedOrderAsync();
            var id = await DeliverAsync(order, rice: 6, oil: 3);
            Assert.True((await Deliveries().GetAsync(id))!.CanReverse);
            await Refused(() => Deliveries().ReverseAsync(id, ""), "reason");
            await Deliveries().ReverseAsync(id, "Customer was closed");

            Assert.Equal((10m, 600m), Held(_goods));
            Assert.Equal((0m, 0m), Held(_other));
            var d = (await Deliveries().GetAsync(id))!;
            Assert.Equal(("Reversed", false), (d.Status, d.CanReverse));
            Assert.Equal("Approved", (await Orders().GetAsync(order))!.Status);
            await Refused(() => Deliveries().ReverseAsync(id, "again"), "Only a posted delivery");
        }

        [Fact]
        public async Task A_draft_can_be_cancelled_and_an_order_closed_short()
        {
            var order = await ApprovedOrderAsync();
            await DeliverAsync(order, rice: 2, oil: 0);
            var draft = await DeliverAsync(order, rice: 1, oil: 0, post: false);
            await Refused(() => Deliveries().CloseOrderAsync(order, "Customer needs no more"), "draft delivery");
            await Deliveries().CancelAsync(draft, "Wrong warehouse");
            await Refused(() => Deliveries().PostAsync(draft), "Only a draft");

            await Deliveries().CloseOrderAsync(order, "Customer needs no more");
            var o = (await Orders().GetAsync(order))!;
            Assert.Equal(("Closed", "Customer needs no more"), (o.Status, o.CloseReason));
            await Refused(() => Deliveries().NewForOrderAsync(order), "approved order");
            await Refused(() => Orders().CancelAsync(order, "too late"), "can no longer be cancelled");
        }

        [Fact]
        public async Task Deliveries_need_the_delivery_permission()
        {
            var order = await ApprovedOrderAsync();
            var form = await Deliveries().NewForOrderAsync(order);
            form.WarehouseId = _warehouse;
            await Refused(() => Deliveries(new TestUser("clerk", SalesPermissions.DeliveryPost)).SaveAsync(form), "permission");
            var id = await Deliveries().SaveAsync(form);
            await Refused(() => Deliveries(new TestUser("clerk", SalesPermissions.DeliveryPost)).PostAsync(id), "permission");
        }

        [Fact]
        public async Task Cost_of_sales_goes_to_accounting_once_on_the_stock_date()
        {
            var order = await ApprovedOrderAsync();
            var id = await DeliverAsync(order, rice: 6, oil: 0);
            await Deliveries().ReverseAsync(id, "Returned at the gate");

            var rows = await Posting().ListAsync(onlyNotSent: true);
            Assert.Equal(new[] { "DN:" + id, "DN-REV:" + id }, rows.Select(r => r.Key));
            Assert.All(rows, r => Assert.Equal((360m, Today, "Delivery"), (r.Amount, r.Date, r.Controller)));

            Assert.Equal(2, await Posting().SendAllAsync());
            var delivered = _accounting.Sent.Single(r => r.SourceKey == "DN:" + id);
            Assert.Equal("Sales", delivered.SourceModule);
            Assert.Equal(new[] { ("5100", 360m, 0m), ("1300", 0m, 360m) }, delivered.Lines.Select(l => (l.AccountCode, l.Debit, l.Credit)));
            var reversed = _accounting.Sent.Single(r => r.SourceKey == "DN-REV:" + id);
            Assert.Equal(new[] { ("5100", 0m, 360m), ("1300", 360m, 0m) }, reversed.Lines.Select(l => (l.AccountCode, l.Debit, l.Credit)));

            Assert.Empty(await Posting().ListAsync(onlyNotSent: true));
            Assert.Equal(0, await Posting().SendAllAsync());
            Assert.Equal(2, (await Posting().ListAsync(onlyNotSent: false)).Count(r => r.VoucherId != null));
        }

        [Fact]
        public async Task A_cost_correction_from_stock_is_listed_and_sent_both_ways()
        {
            // Oil sold below zero at 150, then 3 arrive at 170: 60 more cost of sales.
            var order = await ApprovedOrderAsync(rice: 0.0001m, oil: 3);
            await DeliverAsync(order, rice: 0, oil: 3);
            using (var db = new AppDbContext(_options))
            {
                var uow = new UnitOfWork(db);
                var balance = db.Set<StockBalance>().Single(b => b.ProductId == _other);
                var correction = balance.ShortfallCorrection(3, 510);
                balance.Receive(3, 170);
                balance.ApplyCorrection(correction);
                db.Add(new StockMovement
                {
                    ProductId = _other, WarehouseId = _warehouse, Date = Today, Type = PurchaseInventory.Enums.StockMovementType.NegativeStockCorrection,
                    Value = -correction, ReferenceNumber = "GRN-1"
                });
                db.SaveChanges();
            }
            var row = Assert.Single(await Posting().ListAsync(true), r => r.Key.StartsWith("COR:"));
            Assert.Equal((60m, "GRN-1", ""), (row.Amount, row.DocumentNumber, row.Controller));
            await Posting().SendAsync(row.Key);
            var sent = _accounting.Sent.Single(r => r.SourceKey == row.Key);
            Assert.Equal(new[] { ("5100", 60m, 0m), ("1300", 0m, 60m) }, sent.Lines.Select(l => (l.AccountCode, l.Debit, l.Credit)));
        }

        [Fact]
        public async Task Sending_needs_the_permission_and_both_accounts()
        {
            var order = await ApprovedOrderAsync();
            var id = await DeliverAsync(order, rice: 1, oil: 0);
            await Refused(() => Posting(new TestUser("x", SalesPermissions.PostingManage)).SendAllAsync(), "permission");
            await Refused(() => Posting(stock: false).SendAsync("DN:" + id), "inventory account");
            Assert.Empty(_accounting.Sent);
        }

        [Fact]
        public async Task An_order_goes_through_delivery_invoice_and_receipt_to_accounting()
        {
            var order = await ApprovedOrderAsync(rice: 6, oil: 3);                     // oil is not in stock: it goes negative
            var dn = await DeliverAsync(order, 6, 3);
            var cost = (await Deliveries().GetAsync(dn))!.TotalCost;
            Assert.Equal("Delivered", (await Orders().GetAsync(order))!.Status);

            var invoices = new SalesInvoiceService(Uow(), new TestUser("billing"), new FakeParties());
            var inv = await invoices.SaveAsync(await invoices.NewForOrderAsync(order));
            await invoices.PostAsync(inv);
            var invoice = (await invoices.GetAsync(inv))!;
            Assert.Equal((1700m, 255m, 1955m), (invoice.Net, invoice.Vat, invoice.Total));     // 600 + 600 + 500, VAT 15%

            var receipts = new CustomerReceiptService(Uow(), new TestUser("cashier"), _accounting, new FakeParties());
            var form = await receipts.NewAsync(_customer);
            form.Amount = 1955;
            form.CashAccountCode = "1110";
            Assert.Single(form.Matches).Amount = 1955;
            var rcv = await receipts.SaveAsync(form);
            await receipts.PostAsync(rcv);
            Assert.Equal(0m, (await invoices.GetAsync(inv))!.Unpaid);

            // Accounting: cost of sales, the invoice and the receipt at once; the match once both are posted.
            await Posting().SendAllAsync();
            var cogs = _accounting.Sent.Single(v => v.SourceKey == "DN:" + dn).Lines;
            Assert.Equal((cost, cost), (cogs.Single(l => l.AccountCode == "5100").Debit, cogs.Single(l => l.AccountCode == "1300").Credit));
            Assert.Equal(1955m, _accounting.Receipts.Single().Amount);
            Assert.Equal(1700m, _accounting.Invoices.Single().Lines.Sum(l => l.NetAmount));
            _accounting.PostVoucher("INV:" + inv);
            _accounting.PostVoucher("RCV:" + rcv);
            await Posting().SendAllAsync();
            Assert.Equal(1955m, Assert.Single(_accounting.Matches).Amount);
            Assert.Empty(await Posting().ListAsync(true));
        }

        [Fact]
        public void The_cost_of_sales_journal_balances()
        {
            var lines = SalesPostingBuilder.CostOfSales("5100", "1300", 125.5m);
            Assert.Equal(lines.Sum(l => l.Debit), lines.Sum(l => l.Credit));
            Assert.Empty(SalesPostingBuilder.CostOfSales("5100", "1300", 0));
            Assert.Empty(SalesPostingBuilder.Lines(("5100", 10m), ("5100", -10m)));
        }
    }
}
