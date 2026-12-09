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

namespace Erp.Modules.Sales.Tests
{
    /// <summary>
    /// Slice 4: quotations and sales orders, priced by the real pricing service over Purchase &amp; Inventory's catalog, with fake
    /// Accounting (tax codes and customer parties). EF in-memory: no transactions, row versions or unique indexes.
    /// </summary>
    public class DocumentTests
    {
        private const int Vat15 = 3, Vat5 = 5;
        private static readonly DateTime Today = DateTime.Today;

        private readonly DbContextOptions<AppDbContext> _options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;

        private readonly int _rice, _tea, _service, _customer, _walkIn, _limited;
        private readonly FakeParties _parties = new();

        public DocumentTests()
        {
            using var db = new AppDbContext(_options);
            var unit = new UnitOfMeasure { Code = "PCS", Name = "Piece" };
            var cat = new ProductCategory { Code = "G", Name = "General" };
            var rice = new Product { Code = "RICE", Name = "Rice 5kg", Category = cat, UnitOfMeasure = unit, IsStocked = true, SalePrice = 100 };
            var tea = new Product { Code = "TEA", Name = "Tea", Category = cat, UnitOfMeasure = unit, IsStocked = true, SalePrice = 115, PriceIncludesVat = true, SalesVatCodeId = Vat15 };
            var service = new Product { Code = "INST", Name = "Installation", Category = cat, UnitOfMeasure = unit, IsStocked = false, IsService = true, SalePrice = 1 };
            var customer = Customer.Create("CUS-00001", "Acme", null, "test");
            var limited = Customer.Create("CUS-00002", "Small Shop", null, "test");
            limited.SetDetails("CUS-00002", "Small Shop", null, null, null, null, null, 1000, 15, null, "test");
            var walkIn = Customer.CreateWalkIn("seed");
            db.AddRange(rice, tea, service, customer, limited, walkIn);
            db.Add(new SalesSettings { DefaultVatCodeId = Vat5, DiscountLimitPercent = 10, QuotationValidDays = 30 });
            db.SaveChanges();
            (_rice, _tea, _service, _customer, _limited, _walkIn) = (rice.Id, tea.Id, service.Id, customer.Id, limited.Id, walkIn.Id);
        }

        private UnitOfWork Uow() => new(new AppDbContext(_options));

        private PricingService Pricing(UnitOfWork uow, TestUser user) => new(uow, user, new PiQuery(uow), new FakeGateway());

        private QuotationService Quotations(TestUser? user = null)
        {
            var uow = Uow();
            user ??= new TestUser("maker");
            return new QuotationService(uow, user, Pricing(uow, user));
        }

        private SalesOrderService Orders(TestUser? user = null)
        {
            var uow = Uow();
            user ??= new TestUser("maker");
            return new SalesOrderService(uow, user, Pricing(uow, user), _parties);
        }

        private static DocumentLineEditDto L(int productId, decimal qty, decimal discount = 0, int lineId = 0) =>
            new() { ProductId = productId, Quantity = qty, Discount = discount, LineId = lineId };

        private SalesOrderEditDto Order(params DocumentLineEditDto[] lines) => new() { CustomerId = _customer, Lines = lines.ToList() };

        private static async Task Refused(Func<Task> action, string contains)
        {
            var ex = await Assert.ThrowsAsync<SalesDomainException>(action);
            Assert.Contains(contains, ex.Message);
        }

        private void SetPrice(int productId, decimal price)
        {
            using var db = new AppDbContext(_options);
            db.Set<Product>().Single(p => p.Id == productId).SalePrice = price;
            db.SaveChanges();
        }

        private SalesSettings Settings(Action<SalesSettings> change)
        {
            using var db = new AppDbContext(_options);
            var s = db.Set<SalesSettings>().Single();
            change(s);
            db.SaveChanges();
            return s;
        }

        [Fact]
        public async Task An_order_prices_each_line_and_shows_net_vat_and_total()
        {
            // Rice: 2 x 100 before VAT at the default 5% = 200 + 10. Tea: 1 x 115 including 15% = 100 + 15.
            var id = await Orders().SaveAsync(Order(L(_rice, 2), L(_tea, 1)));
            var o = (await Orders().GetAsync(id))!;
            Assert.StartsWith("SO-", o.Number);
            Assert.Equal("Draft", o.Status);
            Assert.Equal((300m, 25m, 325m), (o.Net, o.Vat, o.Total));
            Assert.Equal(new[] { 5m, 15m }, o.VatByRate.Select(r => r.RatePercent));
            var tea = o.Lines.Single(l => l.ProductId == _tea);
            Assert.Equal((115m, true, 100m, 15m, "PCS"), (tea.UnitPrice, tea.PriceIncludesVat, tea.Net, tea.Vat, tea.UnitCode));
        }

        [Fact]
        public async Task A_saved_line_keeps_its_price_until_prices_are_refreshed()
        {
            var id = await Orders().SaveAsync(Order(L(_rice, 1)));
            SetPrice(_rice, 120);
            var edit = (await Orders().GetForEditAsync(id))!;
            edit.Lines[0].Quantity = 3;
            await Orders().SaveAsync(edit);
            Assert.Equal(100m, (await Orders().GetAsync(id))!.Lines.Single().UnitPrice);

            edit = (await Orders().GetForEditAsync(id))!;
            edit.RefreshPrices = true;
            await Orders().SaveAsync(edit);
            var o = (await Orders().GetAsync(id))!;
            Assert.Equal((120m, 360m), (o.Lines.Single().UnitPrice, o.Net));
        }

        [Fact]
        public async Task A_service_needs_the_customers_price_and_documents_never_take_typed_prices()
        {
            await Refused(() => Orders().SaveAsync(Order(L(_service, 1))), "Set up a price for this customer first");

            var uow = Uow();
            await Pricing(uow, new TestUser("pricer")).SetCustomerPriceAsync(new CustomerPriceEditDto
                { CustomerId = _customer, ProductId = _service, Price = 2000, ValidFrom = Today, VatCodeId = Vat15 });
            var id = await Orders().SaveAsync(Order(L(_service, 1)));
            var line = (await Orders().GetAsync(id))!.Lines.Single();
            Assert.Equal((2000m, 15m, 300m), (line.UnitPrice, line.VatRatePercent, line.Vat));
        }

        [Fact]
        public async Task Changing_the_customer_reprices_the_lines()
        {
            var id = await Orders().SaveAsync(Order(L(_rice, 1)));
            SetPrice(_rice, 130);
            var edit = (await Orders().GetForEditAsync(id))!;
            edit.CustomerId = _limited;
            await Orders().SaveAsync(edit);
            Assert.Equal(130m, (await Orders().GetAsync(id))!.Lines.Single().UnitPrice);
        }

        [Fact]
        public async Task Documents_refuse_the_walk_in_customer_duplicate_items_and_empty_lines()
        {
            var walkIn = Order(L(_rice, 1));
            walkIn.CustomerId = _walkIn;
            await Refused(() => Orders().SaveAsync(walkIn), "point of sale");
            await Refused(() => Orders().SaveAsync(Order(L(_rice, 1), L(_rice, 2))), "only once");
            await Refused(() => Orders().SaveAsync(Order(L(0, 1))), "at least one item");
            await Refused(() => Orders().SaveAsync(Order(L(_rice, 0))), "greater than zero");
        }

        [Fact]
        public async Task A_discount_above_the_limit_needs_the_discount_permission()
        {
            // 10% of 200 is the limit: 20 is fine for anyone, 21 needs Sales.Discount.
            var clerk = new TestUser("clerk", SalesPermissions.Discount);
            var id = await Orders(clerk).SaveAsync(Order(L(_rice, 2, discount: 20)));
            Assert.Equal(180m, (await Orders().GetAsync(id))!.Net);
            await Refused(() => Orders(clerk).SaveAsync(Order(L(_rice, 2, discount: 21))), "needs the discount permission");
            await Orders().SaveAsync(Order(L(_rice, 2, discount: 21)));
        }

        [Fact]
        public async Task Custom_vat_needs_permission_a_reason_and_records_who()
        {
            var dto = Order(L(_rice, 2));   // 200 net, 10 VAT at 5%
            dto.VatOverrideAmount = 12;
            await Refused(() => Orders(new TestUser("clerk", SalesPermissions.VatOverride)).SaveAsync(dto), "permission to change the VAT");
            await Refused(() => Orders().SaveAsync(dto), "reason");

            dto.VatOverrideReason = "Agreed with the customer's VAT office";
            var id = await Orders().SaveAsync(dto);
            var o = (await Orders().GetAsync(id))!;
            Assert.Equal((200m, 10m, 12m, 212m, true, "maker"), (o.Net, o.CalculatedVat, o.Vat, o.Total, o.VatOverridden, o.VatOverrideBy));

            // Someone without the permission can still edit the order as long as the custom VAT stays as it was.
            var edit = (await Orders().GetForEditAsync(id))!;
            edit.Notes = "Call before delivery";
            await Orders(new TestUser("clerk", SalesPermissions.VatOverride)).SaveAsync(edit);
            Assert.Equal(12m, (await Orders().GetAsync(id))!.Vat);

            // A custom rate puts every line on that rate; removing it brings the items' rates back.
            edit = (await Orders().GetForEditAsync(id))!;
            edit.VatOverrideAmount = null;
            edit.VatOverrideRate = 0;
            await Orders().SaveAsync(edit);
            o = (await Orders().GetAsync(id))!;
            Assert.Equal((0m, 200m), (o.Vat, o.Total));
            Assert.Equal(0m, Assert.Single(o.VatByRate).RatePercent);

            edit = (await Orders().GetForEditAsync(id))!;
            edit.VatOverrideRate = null;
            await Orders().SaveAsync(edit);
            o = (await Orders().GetAsync(id))!;
            Assert.Equal((10m, false, (string?)null), (o.Vat, o.VatOverridden, o.VatOverrideBy));
        }

        [Fact]
        public async Task Approving_needs_someone_else_and_makes_the_prospect_a_customer()
        {
            var id = await Orders().SaveAsync(Order(L(_rice, 1)));
            await Refused(() => Orders().ApproveAsync(id), "Only a submitted order");
            await Orders().SubmitAsync(id);
            await Refused(() => Orders().ApproveAsync(id), "someone else must approve");
            await Refused(() => Orders().SaveAsync(new SalesOrderEditDto { Id = id, CustomerId = _customer, Lines = { L(_rice, 2) } }), "Only a draft order");

            var result = await Orders(new TestUser("checker")).ApproveAsync(id);
            Assert.Null(result.Warning);
            var o = (await Orders().GetAsync(id))!;
            Assert.Equal(("Approved", "checker", false), (o.Status, o.ApprovedBy, o.CustomerIsProspect));
            Assert.Equal(_customer, Assert.Single(_parties.Ensured).SourceCustomerId);
        }

        [Fact]
        public async Task Sending_back_returns_the_order_to_draft_with_the_reason()
        {
            var id = await Orders().SaveAsync(Order(L(_rice, 1)));
            await Orders().SubmitAsync(id);
            await Refused(() => Orders(new TestUser("checker")).RejectAsync(id, ""), "reason");
            await Orders(new TestUser("checker")).RejectAsync(id, "Wrong quantity");
            var o = (await Orders().GetAsync(id))!;
            Assert.Equal(("Draft", "Wrong quantity"), (o.Status, o.RejectionReason));
            Assert.Empty(_parties.Ensured);
        }

        [Fact]
        public async Task The_credit_limit_blocks_or_warns_by_setting()
        {
            // Small Shop's limit is 1000. An approved order of 525 leaves room for 475.
            async Task<int> Approved(decimal qty)
            {
                var dto = Order(L(_rice, qty));
                dto.CustomerId = _limited;
                var id = await Orders().SaveAsync(dto);
                await Orders().SubmitAsync(id);
                return id;
            }
            var first = await Approved(5);
            await Orders(new TestUser("checker")).ApproveAsync(first);

            var second = await Approved(5);
            await Refused(() => Orders(new TestUser("checker")).ApproveAsync(second), "over the limit");
            Assert.Equal("Submitted", (await Orders().GetAsync(second))!.Status);

            Settings(s => s.CreditLimitAction = CreditLimitAction.Warn);
            var result = await Orders(new TestUser("checker")).ApproveAsync(second);
            Assert.Contains("Approved over the limit", result.Warning);

            // A cancelled order no longer counts.
            await Orders().CancelAsync(first, "Customer changed their mind");
            Settings(s => s.CreditLimitAction = CreditLimitAction.Block);
            var third = await Approved(4);
            Assert.Null((await Orders(new TestUser("checker")).ApproveAsync(third)).Warning);
        }

        [Fact]
        public async Task A_quotation_is_sent_and_accepted_into_a_draft_order_at_the_quoted_prices()
        {
            var dto = new QuotationEditDto { CustomerId = _customer, Lines = { L(_rice, 2), L(_tea, 1, discount: 5) }, VatOverrideRate = 0, VatOverrideReason = "Export" };
            var qid = await Quotations().SaveAsync(dto);
            var q = (await Quotations().GetAsync(qid))!;
            Assert.StartsWith("SQ-", q.Number);
            Assert.Equal(Today.AddDays(30), q.ValidUntil);
            await Refused(() => Quotations().AcceptAsync(qid), "Only a sent quotation");

            await Quotations().SendAsync(qid);
            SetPrice(_rice, 150);   // a price change after the offer does not touch it
            var orderId = await Quotations().AcceptAsync(qid);

            var o = (await Orders().GetAsync(orderId))!;
            Assert.Equal(("Draft", (int?)qid, q.Number), (o.Status, o.QuotationId, o.QuotationNumber));
            Assert.Equal(100m, o.Lines.Single(l => l.ProductId == _rice).UnitPrice);
            Assert.Equal((q.Net, q.Vat, q.Total, true, (decimal?)0m), (o.Net, o.Vat, o.Total, o.VatOverridden, o.VatOverrideRate));
            q = (await Quotations().GetAsync(qid))!;
            Assert.Equal(("Accepted", (int?)orderId), (q.Status, q.SalesOrderId));
            await Refused(() => Quotations().CancelAsync(qid, "Too late"), "can no longer be cancelled");
        }

        [Fact]
        public async Task An_expired_quotation_cannot_be_sent_or_accepted()
        {
            var qid = await Quotations().SaveAsync(new QuotationEditDto { CustomerId = _customer, ValidUntil = Today, Lines = { L(_rice, 1) } });
            await Quotations().SendAsync(qid);
            using (var db = new AppDbContext(_options))
            {
                // Move the dates back as if the quotation were made last month.
                var q = db.Set<Quotation>().Single();
                db.Entry(q).Property(x => x.DocumentDate).CurrentValue = Today.AddDays(-40);
                db.Entry(q).Property(x => x.ValidUntil).CurrentValue = Today.AddDays(-10);
                db.SaveChanges();
            }
            Assert.Equal("Expired", (await Quotations().GetAsync(qid))!.Status);
            Assert.Single(await Quotations().ListAsync(null, "Expired"));
            await Refused(() => Quotations().AcceptAsync(qid), "expired");
            await Quotations().RejectAsync(qid, "No answer");
        }

        [Fact]
        public async Task Cancelling_needs_a_reason_and_an_order_without_permission_is_refused()
        {
            var id = await Orders().SaveAsync(Order(L(_rice, 1)));
            await Refused(() => Orders().CancelAsync(id, " "), "reason");
            await Orders().CancelAsync(id, "Duplicate");
            Assert.Equal("Cancelled", (await Orders().GetAsync(id))!.Status);
            await Refused(() => Orders(new TestUser("viewer", SalesPermissions.OrderManage)).SaveAsync(Order(L(_rice, 1))), "permission");
            await Refused(() => Quotations(new TestUser("viewer", SalesPermissions.QuotationManage)).SaveAsync(new QuotationEditDto { CustomerId = _customer, Lines = { L(_rice, 1) } }), "permission");
        }

        private class FakeGateway : ISalesAccountingGateway
        {
            public Task<IReadOnlyList<PostingAccountDto>> ListPostingAccountsAsync() =>
                Task.FromResult<IReadOnlyList<PostingAccountDto>>(Array.Empty<PostingAccountDto>());

            public Task<IReadOnlyList<SalesTaxCodeDto>> ListSalesTaxCodesAsync() =>
                Task.FromResult<IReadOnlyList<SalesTaxCodeDto>>(new[] { new SalesTaxCodeDto(Vat15, "VAT15", "VAT 15%", 15), new SalesTaxCodeDto(Vat5, "VAT5", "VAT 5%", 5) });
        }

        /// <summary>Accounting's customer parties: records what was asked and hands out ids.</summary>
        private class FakeParties : ISalesCustomerPartyService
        {
            public List<SalesCustomerPartyRequest> Ensured { get; } = new();

            public Task<int> EnsureAsync(SalesCustomerPartyRequest request, CancellationToken ct = default)
            {
                Ensured.Add(request);
                return Task.FromResult(100 + request.SourceCustomerId);
            }

            public Task LinkAsync(int partyId, int sourceCustomerId, CancellationToken ct = default) => Task.CompletedTask;
            public Task UpdateContactAsync(int partyId, SalesCustomerPartyRequest request, CancellationToken ct = default) => Task.CompletedTask;
            public Task<IReadOnlyList<CustomerPartyDto>> ListCustomersAsync(CancellationToken ct = default) =>
                Task.FromResult<IReadOnlyList<CustomerPartyDto>>(Array.Empty<CustomerPartyDto>());
        }
    }
}
