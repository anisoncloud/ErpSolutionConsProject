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
    /// <summary>
    /// Slice 5c: customer receipts matched to invoices, advances matched later, the receipt and each match sent to Accounting (a match waits
    /// until Accounting has posted both documents), and the credit check counting advances. EF in-memory: no transactions or row versions.
    /// </summary>
    public class ReceiptTests
    {
        private const int Vat15 = 3;
        private static readonly DateTime Today = DateTime.Today;

        private readonly DbContextOptions<AppDbContext> _options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;

        private readonly int _service, _customer, _other;
        private readonly FakeAccounting _accounting = new();

        public ReceiptTests()
        {
            using var db = new AppDbContext(_options);
            var unit = new UnitOfMeasure { Code = "HR", Name = "Hour" };
            var cat = new ProductCategory { Code = "S", Name = "Services" };
            var service = new Product { Code = "CONS", Name = "Consulting", Category = cat, UnitOfMeasure = unit, IsStocked = false, IsService = true };
            var customer = Customer.Create("CUS-00001", "Acme", null, "test");
            var other = Customer.Create("CUS-00002", "Beta", null, "test");
            db.AddRange(service, customer, other);
            db.Add(new SalesSettings
            {
                ProductIncomeAccount = "4100", ServiceIncomeAccount = "4200", CostOfSalesAccount = "5100", CashOverShortAccount = "6900", DefaultVatCodeId = Vat15
            });
            db.SaveChanges();
            db.Add(CustomerPrice.Create(customer.Id, service.Id, 500, false, null, Today.AddDays(-1), null, "test"));
            db.Add(CustomerPrice.Create(other.Id, service.Id, 500, false, null, Today.AddDays(-1), null, "test"));
            db.SaveChanges();
            (_service, _customer, _other) = (service.Id, customer.Id, other.Id);
        }

        private UnitOfWork Uow() => new(new AppDbContext(_options));

        private SalesOrderService Orders(TestUser? user = null)
        {
            var uow = Uow();
            user ??= new TestUser("maker");
            return new SalesOrderService(uow, user, new PricingService(uow, user, new PiQuery(uow), new FakeTaxCodes(Vat15)), new FakeParties());
        }

        private SalesInvoiceService Invoices() => new(Uow(), new TestUser("billing"), new FakeParties());
        private CustomerReceiptService Receipts(TestUser? user = null) => new(Uow(), user ?? new TestUser("cashier"), _accounting, new FakeParties());
        private SalesPostingService Posting() => new(Uow(), new TestUser("accountant"), _accounting);

        private static async Task Refused(Func<Task> action, string contains)
        {
            var ex = await Assert.ThrowsAsync<SalesDomainException>(action);
            Assert.Contains(contains, ex.Message);
        }

        /// <summary>An approved order for consulting hours (500 + 15% = 575 an hour), invoiced and, unless told not to, posted.</summary>
        private async Task<int> InvoiceAsync(decimal hours = 2, int? customerId = null, bool post = true)
        {
            var order = await Orders().SaveAsync(new SalesOrderEditDto
            {
                CustomerId = customerId ?? _customer, Lines = { new DocumentLineEditDto { ProductId = _service, Quantity = hours } }
            });
            await Orders().SubmitAsync(order);
            await Orders(new TestUser("checker")).ApproveAsync(order);
            var id = await Invoices().SaveAsync(await Invoices().NewForOrderAsync(order));
            if (post) await Invoices().PostAsync(id);
            return id;
        }

        private async Task<int> ReceiptAsync(decimal amount, bool post = true, params (int Invoice, decimal Amount)[] matches)
        {
            var form = await Receipts().NewAsync(_customer);
            form.Amount = amount;
            form.CashAccountCode = "1110";
            foreach (var m in form.Matches) m.Amount = matches.FirstOrDefault(x => x.Invoice == m.InvoiceId).Amount;
            var id = await Receipts().SaveAsync(form);
            if (post) await Receipts().PostAsync(id);
            return id;
        }

        private async Task<(decimal Paid, decimal Unpaid)> PaidAsync(int invoiceId)
        {
            var i = (await Invoices().GetAsync(invoiceId))!;
            return (i.PaidAmount, i.Unpaid);
        }

        [Fact]
        public async Task A_receipt_pays_the_invoices_it_is_matched_to_and_keeps_the_rest_as_an_advance()
        {
            var inv = await InvoiceAsync();                                     // 1,150
            var form = await Receipts().NewAsync(_customer);
            Assert.Equal((inv, 1150m), (Assert.Single(form.Matches).InvoiceId, form.Matches[0].Unpaid));

            var id = await ReceiptAsync(1500, true, (inv, 1150));
            var r = (await Receipts().GetAsync(id))!;
            Assert.StartsWith("RCV-", r.Number);
            Assert.Equal(("Posted", 1500m, 1150m, 350m), (r.Status, r.Amount, r.Matched, r.Unallocated));
            Assert.Equal("1110 - Cash in hand", r.CashAccount);
            Assert.Equal((1150m, 0m), await PaidAsync(inv));
            var payment = Assert.Single(await Receipts().ListForInvoiceAsync(inv));
            Assert.Equal((id, 1150m, Today), (payment.ReceiptId, payment.Amount, payment.AppliedOn!.Value));
            Assert.Empty((await Receipts().NewAsync(_customer)).Matches);       // nothing left unpaid
        }

        [Fact]
        public async Task Matches_beyond_what_is_unpaid_or_received_or_on_other_documents_are_refused()
        {
            var inv = await InvoiceAsync();
            await Refused(() => ReceiptAsync(2000, false, (inv, 1150.01m)), "only 1,150.00 is unpaid");
            await Refused(() => ReceiptAsync(1000, false, (inv, 1100)), "more than the receipt has to match");

            var draft = await InvoiceAsync(1, post: false);
            var foreign = await InvoiceAsync(1, _other);
            var form = await Receipts().NewAsync(_customer);
            form.Amount = 100; form.CashAccountCode = "1110";
            form.Matches = new() { new ReceiptMatchDto { InvoiceId = draft, Amount = 50 } };
            await Refused(() => Receipts().SaveAsync(form), "not posted");
            form.Matches = new() { new ReceiptMatchDto { InvoiceId = foreign, Amount = 50 } };
            await Refused(() => Receipts().SaveAsync(form), "another customer");
        }

        [Fact]
        public async Task Two_drafts_cannot_both_pay_the_same_amount()
        {
            var inv = await InvoiceAsync();
            var first = await ReceiptAsync(1150, false, (inv, 1150));
            var second = await ReceiptAsync(1150, false, (inv, 1150));
            await Receipts().PostAsync(first);
            await Refused(() => Receipts().PostAsync(second), "only 0.00 is unpaid");
        }

        [Fact]
        public async Task An_advance_is_matched_later_oldest_due_first()
        {
            var advance = await ReceiptAsync(800);
            Assert.Equal(800m, (await Receipts().GetAsync(advance))!.Unallocated);
            await Refused(() => Receipts().NewMatchAsync(advance), "no unpaid");

            var a = await InvoiceAsync(1);                                      // 575
            var b = await InvoiceAsync(1);                                      // 575
            var form = await Receipts().NewMatchAsync(advance);
            Assert.Equal(new[] { (a, 575m), (b, 225m) }, form.Matches.Select(m => (m.InvoiceId, m.Amount)));
            await Refused(() => Receipts().MatchAsync(advance, new[] { new ReceiptMatchDto { InvoiceId = a, Amount = 575 }, new ReceiptMatchDto { InvoiceId = b, Amount = 300 } }),
                "more than the receipt has to match");
            await Receipts().MatchAsync(advance, form.Matches);

            Assert.Equal((575m, 0m), await PaidAsync(a));
            Assert.Equal((225m, 350m), await PaidAsync(b));
            var r = (await Receipts().GetAsync(advance))!;
            Assert.Equal((0m, 2), (r.Unallocated, r.Allocations.Count));
            await Refused(() => Receipts().NewMatchAsync(advance), "no advance left");
        }

        [Fact]
        public async Task Recording_rules_and_permission()
        {
            var form = await Receipts().NewAsync(_customer);
            form.Amount = 100; form.CashAccountCode = "1110";
            form.Method = ReceiptMethod.Cheque;
            await Refused(() => Receipts().SaveAsync(form), "cheque number");
            form.Reference = "CHQ 123456";
            form.ReceiptDate = Today.AddDays(1);
            await Refused(() => Receipts().SaveAsync(form), "future");
            form.ReceiptDate = Today;
            form.CashAccountCode = "4200";
            await Refused(() => Receipts().SaveAsync(form), "cash or bank account");
            form.CashAccountCode = "1120";
            await Refused(() => Receipts(new TestUser("x", SalesPermissions.ReceiptManage)).SaveAsync(form), "permission");

            var id = await Receipts().SaveAsync(form);
            await Receipts().CancelAsync(id, "Cheque returned before banking");
            await Refused(() => Receipts().PostAsync(id), "Only a draft");
            Assert.Equal("Cancelled", (await Receipts().GetAsync(id))!.Status);
        }

        [Fact]
        public async Task The_receipt_goes_to_accounting_at_once_and_its_match_once_both_are_posted()
        {
            var inv = await InvoiceAsync();
            var rcv = await ReceiptAsync(1150, true, (inv, 1150));
            var rows = await Posting().ListAsync(true);
            var match = Assert.Single(rows, r => r.Key.StartsWith("MATCH:"));
            Assert.Contains("has not posted", match.WaitingFor);

            Assert.Equal(2, await Posting().SendAllAsync());                     // the invoice and the receipt; the match waits
            var sent = Assert.Single(_accounting.Receipts);
            Assert.Equal(("RCV:" + rcv, 100 + _customer, "1110", 1150m), (sent.SourceKey, sent.CustomerPartyId, sent.CashAccountCode, sent.Amount));
            Assert.Empty(_accounting.Matches);

            _accounting.PostVoucher("RCV:" + rcv);
            Assert.Contains("INV-", Assert.Single(await Posting().ListAsync(true)).WaitingFor);
            _accounting.PostVoucher("INV:" + inv);
            match = Assert.Single(await Posting().ListAsync(true));
            Assert.Null(match.WaitingFor);
            Assert.Equal(1, await Posting().SendAllAsync());
            var m = Assert.Single(_accounting.Matches);
            Assert.Equal(("RCV:" + rcv, "INV:" + inv, 1150m, Today), (m.CreditSourceKey, m.InvoiceSourceKey, m.Amount, m.Date));
            Assert.Empty(await Posting().ListAsync(true));
            await Posting().SendAsync(match.Key);                                // again: nothing new
            Assert.Single(_accounting.Matches);
        }

        [Fact]
        public async Task Advances_reduce_what_the_credit_check_counts()
        {
            using (var db = new AppDbContext(_options))
            {
                db.Set<Customer>().Single(c => c.Id == _customer).SetDetails("CUS-00001", "Acme", null, null, null, null, null, 1200, 30, null, "test");
                db.SaveChanges();
            }
            await InvoiceAsync();                                               // 1,150 unpaid
            var next = await Orders().SaveAsync(new SalesOrderEditDto { CustomerId = _customer, Lines = { new DocumentLineEditDto { ProductId = _service, Quantity = 1 } } });
            await Orders().SubmitAsync(next);
            await Refused(() => Orders(new TestUser("checker")).ApproveAsync(next), "unpaid invoices less advances and credits are 1,150.00");

            await ReceiptAsync(600);                                            // an advance, not matched
            await Orders(new TestUser("checker")).ApproveAsync(next);           // 550 + 575 = 1,125
            Assert.Equal("Approved", (await Orders().GetAsync(next))!.Status);
        }

        [Fact]
        public void A_receipt_keeps_its_amount_and_matches_consistent()
        {
            var r = CustomerReceipt.Create("RCV-1", 1, "a");
            r.SetDetails(1, Today, ReceiptMethod.Cash, null, "1110", "Cash", 100, null, Today, "a");
            Assert.Throws<SalesDomainException>(() => r.SetDetails(1, Today, ReceiptMethod.Cash, null, "1110", "Cash", 10.005m, null, Today, "a"));
            Assert.Throws<SalesDomainException>(() => r.SetAllocations(new[] { (5, 60m), (5, 10m) }, "a"));
            r.SetAllocations(new[] { (5, 60m) }, "a");
            Assert.Equal(0m, r.Unallocated);                                     // a draft holds no advance
            r.Post(7, DateTime.UtcNow, "a");
            Assert.Equal(40m, r.Unallocated);
            Assert.Throws<SalesDomainException>(() => r.Match(new[] { (6, 41m) }, Today, "a"));
        }
    }
}
