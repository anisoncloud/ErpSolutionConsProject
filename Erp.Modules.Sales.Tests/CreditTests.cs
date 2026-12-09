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
    /// Slice 6: returns (goods back in stock at the cost they left with, and their credit note) and credit notes on their own, both
    /// maker-checker; credit notes at the invoice's prices and VAT, paying their invoice first and leaving the rest as customer credit.
    /// EF in-memory: no transactions or row versions.
    /// </summary>
    public class CreditTests
    {
        private const int Vat15 = 3;
        private static readonly DateTime Today = DateTime.Today;

        private readonly DbContextOptions<AppDbContext> _options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;

        private readonly int _rice, _oil, _service, _customer, _warehouse;
        private readonly FakeAccounting _accounting = new();

        public CreditTests()
        {
            using var db = new AppDbContext(_options);
            var unit = new UnitOfMeasure { Code = "PCS", Name = "Piece" };
            var cat = new ProductCategory { Code = "G", Name = "General" };
            var rice = new Product { Code = "RICE", Name = "Rice", Category = cat, UnitOfMeasure = unit, IsStocked = true, SalePrice = 100, PurchasePrice = 60 };
            var oil = new Product { Code = "OIL", Name = "Oil", Category = cat, UnitOfMeasure = unit, IsStocked = true, SalePrice = 200, PurchasePrice = 150 };
            var service = new Product { Code = "INST", Name = "Installation", Category = cat, UnitOfMeasure = unit, IsStocked = false, IsService = true };
            var warehouse = new Warehouse { Code = "MAIN", Name = "Main" };
            var customer = Customer.Create("CUS-00001", "Acme", null, "test");
            db.AddRange(rice, oil, service, warehouse, customer);
            db.Add(new SalesSettings
            {
                ProductIncomeAccount = "4100", ServiceIncomeAccount = "4200", CostOfSalesAccount = "5100", CashOverShortAccount = "6900", DefaultVatCodeId = Vat15
            });
            db.Add(new PostingSettings { InventoryAccount = "1300" });
            db.SaveChanges();
            var riceStock = new StockBalance { ProductId = rice.Id, WarehouseId = warehouse.Id };
            riceStock.Receive(10, 60);
            var oilStock = new StockBalance { ProductId = oil.Id, WarehouseId = warehouse.Id };
            oilStock.Receive(10, 150);
            db.AddRange(riceStock, oilStock);
            db.Add(CustomerPrice.Create(customer.Id, service.Id, 500, false, null, Today.AddDays(-1), null, "test"));
            db.SaveChanges();
            (_rice, _oil, _service, _customer, _warehouse) = (rice.Id, oil.Id, service.Id, customer.Id, warehouse.Id);
        }

        private UnitOfWork Uow() => new(new AppDbContext(_options));

        private SalesOrderService Orders(TestUser? user = null)
        {
            var uow = Uow();
            user ??= new TestUser("maker");
            return new SalesOrderService(uow, user, new PricingService(uow, user, new PiQuery(uow), new FakeTaxCodes(Vat15)), new FakeParties());
        }

        private DeliveryService Deliveries() { var uow = Uow(); return new DeliveryService(uow, new TestUser("store"), new PiStock(uow)); }
        private SalesInvoiceService Invoices() => new(Uow(), new TestUser("billing"), new FakeParties());
        private SalesReturnService Returns(string user = "clerk") { var uow = Uow(); return new SalesReturnService(uow, new TestUser(user), new PiStock(uow)); }
        private CreditNoteService Notes(string user = "clerk") => new(Uow(), new TestUser(user));
        private SalesPostingService Posting() { var uow = Uow(); return new SalesPostingService(uow, new TestUser("accountant"), _accounting, new PiStock(uow)); }

        private static async Task Refused(Func<Task> action, string contains)
        {
            var ex = await Assert.ThrowsAsync<SalesDomainException>(action);
            Assert.Contains(contains, ex.Message);
        }

        /// <summary>
        /// An order for 6 rice (100), 3 oil (200) and one installation (500) at VAT 15% (net 1,700, VAT 255, total 1,955), all delivered
        /// (rice left at 60, oil at 150), invoiced and posted. Returns the invoice.
        /// </summary>
        private async Task<int> InvoicedAsync(decimal? vatAmount = null, bool services = true)
        {
            var dto = new SalesOrderEditDto
            {
                CustomerId = _customer, VatOverrideAmount = vatAmount, VatOverrideReason = vatAmount is null ? null : "Agreed with the customer",
                Lines = { new DocumentLineEditDto { ProductId = _rice, Quantity = 6 }, new DocumentLineEditDto { ProductId = _oil, Quantity = 3 } }
            };
            if (services) dto.Lines.Add(new DocumentLineEditDto { ProductId = _service, Quantity = 1 });
            var order = await Orders().SaveAsync(dto);
            await Orders().SubmitAsync(order);
            await Orders(new TestUser("checker")).ApproveAsync(order);
            var form = await Deliveries().NewForOrderAsync(order);
            form.WarehouseId = _warehouse;
            foreach (var l in form.Lines) l.Quantity = l.ProductCode == "RICE" ? 6 : 3;
            await Deliveries().PostAsync(await Deliveries().SaveAsync(form));
            var id = await Invoices().SaveAsync(await Invoices().NewForOrderAsync(order));
            await Invoices().PostAsync(id);
            return id;
        }

        /// <summary>An approved order for one installation (575), invoiced and posted.</summary>
        private async Task<int> ServiceInvoiceAsync()
        {
            var order = await Orders().SaveAsync(new SalesOrderEditDto { CustomerId = _customer, Lines = { new DocumentLineEditDto { ProductId = _service, Quantity = 1 } } });
            await Orders().SubmitAsync(order);
            await Orders(new TestUser("checker")).ApproveAsync(order);
            var id = await Invoices().SaveAsync(await Invoices().NewForOrderAsync(order));
            await Invoices().PostAsync(id);
            return id;
        }

        private SalesInvoice Stored(int id)
        {
            using var db = new AppDbContext(_options);
            return db.Set<SalesInvoice>().Include(i => i.Lines).Include(i => i.VatLines).Single(i => i.Id == id);
        }

        private int Line(int invoiceId, string code) => Stored(invoiceId).Lines.Single(l => l.ProductCode == code).Id;

        private StockBalance Stock(int productId)
        {
            using var db = new AppDbContext(_options);
            return db.Set<StockBalance>().Single(b => b.ProductId == productId && b.WarehouseId == _warehouse);
        }

        /// <summary>A return of the given quantities, saved and submitted by "clerk".</summary>
        private async Task<int> SubmittedReturnAsync(int invoiceId, params (string Code, decimal Quantity)[] quantities)
        {
            var form = await Returns().NewForInvoiceAsync(invoiceId);
            form.Reason = "Damaged in transit";
            foreach (var l in form.Lines) l.Quantity = quantities.FirstOrDefault(q => q.Code == l.ProductCode).Quantity;
            var id = await Returns().SaveAsync(form);
            await Returns().SubmitAsync(id);
            return id;
        }

        /// <summary>A credit note of the given quantities, saved and submitted by "clerk"; approved by "checker" unless told not to.</summary>
        private async Task<int> NoteAsync(int invoiceId, bool approve = true, params (string Code, decimal Quantity)[] quantities)
        {
            var form = await Notes().NewForInvoiceAsync(invoiceId);
            form.Reason = "Price allowance";
            foreach (var l in form.Lines) l.Quantity = quantities.FirstOrDefault(q => q.Code == l.ProductCode).Quantity;
            var id = await Notes().SaveAsync(form);
            await Notes().SubmitAsync(id);
            if (approve) await Notes("checker").ApproveAsync(id);
            return id;
        }

        [Fact]
        public async Task An_approved_return_puts_the_goods_back_at_the_cost_they_left_with_and_makes_its_credit_note()
        {
            var inv = await InvoicedAsync();
            Assert.Equal((4m, 240m), (Stock(_rice).Quantity, Stock(_rice).Value));
            var form = await Returns().NewForInvoiceAsync(inv);
            Assert.Equal(new[] { "RICE", "OIL" }, form.Lines.Select(l => l.ProductCode));   // no services
            Assert.Equal(_warehouse, form.WarehouseId);                                       // where the goods left from

            var id = await SubmittedReturnAsync(inv, ("RICE", 2));
            Assert.Equal((4m, 240m), (Stock(_rice).Quantity, Stock(_rice).Value));           // nothing moves before approval
            await Refused(() => Returns().ApproveAsync(id), "someone else must approve");
            await Returns("checker").ApproveAsync(id);

            Assert.Equal((6m, 360m), (Stock(_rice).Quantity, Stock(_rice).Value));           // 2 back at 60
            var r = (await Returns().GetAsync(id))!;
            Assert.StartsWith("SR-", r.Number);
            Assert.Equal(("Approved", 120m, Today), (r.Status, r.TotalCost, r.StockDate!.Value));
            Assert.StartsWith("CN-", r.CreditNoteNumber);

            var cn = (await Notes().GetAsync(r.CreditNoteId!.Value))!;
            Assert.Equal(("Approved", "clerk", "checker", id), (cn.Status, cn.CreatedBy, cn.ApprovedBy, cn.SalesReturnId!.Value));
            Assert.Equal((200m, 30m, 230m, 0m), (cn.Net, cn.Vat, cn.Total, cn.Unallocated));
            var use = Assert.Single(cn.Uses);
            Assert.Equal((inv, 230m), (use.DocumentId, use.Amount));                         // paid what the invoice owed
            var i = Stored(inv);
            Assert.Equal((230m, 2m), (i.PaidAmount, i.Lines.Single(l => l.ProductCode == "RICE").CreditedQuantity));

            // A return's credit note goes with the return.
            await Refused(() => Notes().CancelAsync(cn.Id, "Not needed"), "cancelled with the return");
            // What is left to return: 4 rice.
            Assert.Equal(4m, (await Returns().NewForInvoiceAsync(inv)).Lines.Single(l => l.ProductCode == "RICE").Open);
        }

        [Fact]
        public async Task Returns_cannot_take_back_services_or_more_than_was_invoiced()
        {
            var inv = await InvoicedAsync();
            var form = await Returns().NewForInvoiceAsync(inv);
            form.Reason = "Wrong item";
            form.Lines = new() { new CreditLineEditDto { SalesInvoiceLineId = Line(inv, "INST"), Quantity = 1 } };
            await Refused(() => Returns().SaveAsync(form), "credit note");
            form.Lines = new() { new CreditLineEditDto { SalesInvoiceLineId = Line(inv, "RICE"), Quantity = 7 } };
            await Refused(() => Returns().SaveAsync(form), "Only 6");
            form.Lines = new() { new CreditLineEditDto { SalesInvoiceLineId = Line(inv, "RICE"), Quantity = 1 } };
            form.Reason = "";
            await Refused(() => Returns().SaveAsync(form), "reason");
            form.Reason = "Wrong item";
            form.ReturnDate = Today.AddDays(1);
            await Refused(() => Returns().SaveAsync(form), "future");
        }

        [Fact]
        public async Task Credit_notes_for_all_of_an_invoice_add_up_to_it_exactly_even_with_typed_vat()
        {
            var inv = await InvoicedAsync(vatAmount: 250);                                    // VAT typed, not 255
            var first = await NoteAsync(inv, true, ("RICE", 1), ("OIL", 1));
            var second = await NoteAsync(inv, true, ("RICE", 5), ("OIL", 2), ("INST", 1));
            await Refused(() => Notes().NewForInvoiceAsync(inv), "already credited");

            var invoice = Stored(inv);
            var a = (await Notes().GetAsync(first))!;
            var b = (await Notes().GetAsync(second))!;
            Assert.Equal((invoice.Net, invoice.Vat, invoice.Total), (a.Net + b.Net, a.Vat + b.Vat, a.Total + b.Total));
            Assert.Equal(invoice.VatLines.Sum(v => v.Base), a.VatByCode.Sum(v => v.Base) + b.VatByCode.Sum(v => v.Base));
            Assert.Equal(Math.Round(250m * 300 / 1700, 2), a.Vat);                          // its share of the VAT charged
            Assert.All(invoice.Lines, l => Assert.Equal(l.Quantity, l.CreditedQuantity));
            Assert.Equal(invoice.Total, invoice.PaidAmount);                                  // the credits paid it all
        }

        [Fact]
        public async Task A_credit_note_is_worked_out_again_when_approved_so_two_drafts_cannot_credit_the_same_goods()
        {
            var inv = await InvoicedAsync();
            var one = await NoteAsync(inv, false, ("RICE", 6));
            var two = await NoteAsync(inv, false, ("RICE", 6));
            await Notes("checker").ApproveAsync(one);
            await Refused(() => Notes("checker").ApproveAsync(two), "Only 0");
            Assert.Equal("Submitted", (await Notes().GetAsync(two))!.Status);
        }

        [Fact]
        public async Task Credit_notes_go_through_maker_checker()
        {
            var inv = await InvoicedAsync();
            var id = await NoteAsync(inv, false, ("INST", 1));
            await Refused(() => Notes().ApproveAsync(id), "someone else must approve");
            var edit = (await Notes().GetForEditAsync(id))!;
            await Refused(() => Notes().SaveAsync(edit), "Only a draft");

            await Notes("checker").RejectAsync(id, "Wrong amount");
            var cn = (await Notes().GetAsync(id))!;
            Assert.Equal(("Draft", "Wrong amount"), (cn.Status, cn.RejectionReason));
            await Refused(() => Notes("checker").ApproveAsync(id), "Only a submitted");

            var selfApprover = new SelfApprover("clerk");
            await Notes().SubmitAsync(id);
            await new CreditNoteService(Uow(), selfApprover).ApproveAsync(id);              // with Sales.Approval.Self
            Assert.Equal("Approved", (await Notes().GetAsync(id))!.Status);
            await Refused(() => Notes().CancelAsync(id, "Changed mind"), "can no longer be cancelled");

            var noRights = new CreditNoteService(Uow(), new TestUser("viewer", SalesPermissions.ReturnManage));
            var fresh = await Notes().NewForInvoiceAsync(inv);
            await Refused(() => noRights.SaveAsync(fresh), "permission");
        }

        [Fact]
        public async Task Credit_beyond_what_the_invoice_owes_is_customer_credit_counted_in_the_credit_check_and_used_later()
        {
            var inv = await InvoicedAsync();
            using (var db = new AppDbContext(_options))
            {
                db.Set<SalesInvoice>().Single(i => i.Id == inv).ApplyPayment(_customer, 1500, "test");   // 455 left unpaid
                db.SaveChanges();
            }
            var id = await NoteAsync(inv, true, ("INST", 1), ("OIL", 1));                    // 575 + 230 = 805
            var cn = (await Notes().GetAsync(id))!;
            Assert.Equal((805m, 350m), (cn.Total, cn.Unallocated));                           // 455 paid the invoice
            Assert.Equal(Stored(inv).Total, Stored(inv).PaidAmount);
            Assert.False(cn.CustomerHasUnpaid);
            await Refused(() => Notes().NewMatchAsync(id), "no unpaid");

            var other = await ServiceInvoiceAsync();                                          // 575
            using (var db = new AppDbContext(_options))
            {
                db.Set<Customer>().Single(c => c.Id == _customer).SetDetails("CUS-00001", "Acme", null, null, null, null, null, 300, 30, null, "test");
                db.SaveChanges();
            }
            var next = await Orders().SaveAsync(new SalesOrderEditDto { CustomerId = _customer, Lines = { new DocumentLineEditDto { ProductId = _service, Quantity = 1 } } });
            await Orders().SubmitAsync(next);
            await Refused(() => Orders(new TestUser("checker")).ApproveAsync(next), "unpaid invoices less advances and credits are 225.00");

            var match = await Notes().NewMatchAsync(id);
            Assert.Equal((other, 350m), (Assert.Single(match.Matches).InvoiceId, match.Matches[0].Amount));
            match.Matches[0].Amount = 400;
            await Refused(() => Notes().MatchAsync(id, match.Matches), "more than the credit note has left");
            match.Matches[0].Amount = 350;
            await Notes().MatchAsync(id, match.Matches);
            Assert.Equal((350m, 225m), (Stored(other).PaidAmount, Stored(other).Unpaid));
            Assert.Equal(0m, (await Notes().GetAsync(id))!.Unallocated);
        }

        [Fact]
        public async Task Accounting_gets_the_credit_note_the_cost_back_in_stock_and_the_match_once_both_are_posted()
        {
            var inv = await InvoicedAsync();
            var rid = await SubmittedReturnAsync(inv, ("RICE", 2), ("OIL", 1));
            await Returns("checker").ApproveAsync(rid);
            var r = (await Returns().GetAsync(rid))!;
            var cnKey = "CN:" + r.CreditNoteId;
            int allocation;
            using (var db = new AppDbContext(_options)) allocation = db.Set<CreditAllocation>().Single().Id;

            var rows = await Posting().ListAsync(true);
            Assert.Contains(rows, x => x.Key == cnKey);
            Assert.Contains(rows, x => x.Key == "SR:" + rid);
            var match = Assert.Single(rows, x => x.Key == "CMATCH:" + allocation);
            Assert.NotNull(match.WaitingFor);

            await Posting().SendAsync(cnKey);
            var note = Assert.Single(_accounting.CreditNotes);
            Assert.Equal(new[] { ("4100", 400m) }, note.Lines.Select(l => (l.AccountCode, l.NetAmount)));
            var vat = Assert.Single(note.Vat);
            Assert.Equal((Vat15, 400m, 60m, 15m), (vat.VatCodeId, vat.Base, vat.Amount, vat.RatePercent));
            Assert.Equal(100 + _customer, note.CustomerPartyId);

            await Posting().SendAsync("SR:" + rid);                                            // 2 x 60 + 150 back into inventory
            var cost = Assert.Single(_accounting.Sent, s => s.SourceKey == "SR:" + rid);
            Assert.Equal(new[] { ("1300", 270m, 0m), ("5100", 0m, 270m) }, cost.Lines.Select(l => (l.AccountCode, l.Debit, l.Credit)).OrderBy(l => l.AccountCode));

            await Posting().SendAllAsync();
            Assert.Empty(_accounting.Matches);                                                // Accounting has not posted them yet
            _accounting.PostVoucher(cnKey);
            _accounting.PostVoucher("INV:" + inv);
            await Posting().SendAllAsync();
            var m = Assert.Single(_accounting.Matches);
            Assert.Equal((cnKey, "INV:" + inv, 460m), (m.CreditSourceKey, m.InvoiceSourceKey, m.Amount));
        }

        [Fact]
        public void The_calculator_shares_discount_and_vat_by_what_is_credited_so_far()
        {
            var invoice = Stored(InvoicedAsync().GetAwaiter().GetResult());
            var rice = invoice.Lines.Single(l => l.ProductCode == "RICE");
            var calc = CreditCalculator.Calculate(invoice, new Dictionary<int, decimal> { [rice.Id] = 1 });
            var (_, line) = Assert.Single(calc.Lines);
            Assert.Equal((100m, 15m, 115m), (line.Net, line.Vat, line.Total));
            Assert.Equal((100m, 15m), (calc.Net, calc.Vat));
            Assert.Throws<SalesDomainException>(() => CreditCalculator.Calculate(invoice, new Dictionary<int, decimal> { [rice.Id] = -1 }));
            Assert.Throws<SalesDomainException>(() => CreditCalculator.Calculate(invoice, new Dictionary<int, decimal> { [999] = 1 }));
        }

        private class SelfApprover : ISalesUserContext
        {
            public SelfApprover(string name) => UserName = name;
            public string? UserName { get; }
            public bool HasPermission(string permission) => true;
        }
    }
}
