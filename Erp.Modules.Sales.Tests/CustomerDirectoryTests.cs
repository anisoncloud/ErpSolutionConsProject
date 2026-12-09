using Erp.Core.Contracts.Crm;
using Erp.Infrastructure.Data;
using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Security;
using Erp.Modules.Sales.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;
using A = Erp.Modules.Accounting;

namespace Erp.Modules.Sales.Tests
{
    /// <summary>
    /// Slice 2: the customer directory, promotion to an Accounting customer, CRM and Accounting imports. Real UnitOfWork and the real
    /// Accounting party service on EF's in-memory database (no transactions, row versions or unique indexes there).
    /// </summary>
    public class CustomerDirectoryTests
    {
        private const int WonCrmId = 41, NewCrmId = 42;

        private readonly DbContextOptions<AppDbContext> _options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;

        private readonly FakeCrm _crm = new();

        public CustomerDirectoryTests()
        {
            using var db = Db();
            var roots = Enum.GetValues<A.Enums.AccountType>()
                .ToDictionary(t => t, t => A.Entities.Account.CreateRoot(null, $"{(int)t}000", t.ToString(), t));
            var chart = A.Services.ChartTemplates.Build(roots);
            db.AddRange(roots.Values);
            db.AddRange(chart);
            db.SaveChanges();
            var receivable = chart.First(a => a.Name == "Accounts Receivable");
            // A customer entered by hand in Accounting, and one CRM made when its company was won.
            var manual = A.Entities.Party.Create(null, A.Enums.PartyKind.Customer, "C1", "Hand Made Ltd", receivable, "test");
            manual.Update("C1", "Hand Made Ltd", receivable, "Rahim", "01711-000001", null, "Dhaka", null, "BIN1", 5000, 15, "test", false);
            var won = A.Entities.Party.Create(null, A.Enums.PartyKind.Customer, "CUS-00041", "Won Company", receivable, "test");
            won.LinkCrm(WonCrmId, "test");
            db.AddRange(manual, won);
            db.Add(Customer.CreateWalkIn("seed"));
            db.SaveChanges();

            _crm.Companies.Add(new CrmCustomerDto(WonCrmId, "Won Company", "Gulshan", "01811-111111", "won@example.com", true, "Karim", "01811-222222", "karim@example.com"));
            _crm.Companies.Add(new CrmCustomerDto(NewCrmId, "New Lead Ltd", null, null, null, true, "Sara", "01911-333333", null));
        }

        private AppDbContext Db() => new(_options);
        private UnitOfWork Uow() => new(Db());

        private static A.Services.SalesCustomerPartyService Parties(UnitOfWork uow, A.Services.AccountingOptions? options = null)
        {
            var accountant = new Accountant();
            return new A.Services.SalesCustomerPartyService(uow, accountant, new A.Services.AuditService(uow, accountant), options);
        }

        /// <summary>The directory and Accounting on one unit of work, as one web request has.</summary>
        private CustomerDirectoryService Directory(TestUser? user = null, bool accounting = true, bool crm = true)
        {
            var uow = Uow();
            return new CustomerDirectoryService(uow, user ?? new TestUser("clerk"), accounting ? Parties(uow) : null, crm ? _crm : null);
        }

        private async Task<int?> PromoteAsync(int customerId, A.Services.AccountingOptions? options = null)
        {
            var uow = Uow();
            return await CustomerPromotion.EnsureAsync(uow, Parties(uow, options), customerId, "seller");
        }

        private List<A.Entities.Party> CustomerParties()
        {
            using var db = Db();
            return db.Set<A.Entities.Party>().Include(p => p.ControlAccount).Where(p => p.Kind == A.Enums.PartyKind.Customer).ToList();
        }

        private int WalkInId()
        {
            using var db = Db();
            return db.Set<Customer>().Single(c => c.IsWalkIn).Id;
        }

        private static CustomerEditDto NewCustomer(string name = "Acme Traders", string? phone = "+880 1711-555 666") => new()
        {
            Name = name, Phone = phone, PaymentTermsDays = 30, CreditLimit = 10000, Bin = "BIN-9",
            Contacts = { new CustomerContactDto { Name = "Buyer One", Phone = "01700000001" }, new CustomerContactDto { Name = "Accounts", IsPrimary = true }, new CustomerContactDto() }
        };

        private static async Task Refused(Func<Task> action, string contains)
        {
            var ex = await Assert.ThrowsAsync<SalesDomainException>(action);
            Assert.Contains(contains, ex.Message);
        }

        [Fact]
        public async Task A_new_customer_gets_a_code_and_starts_as_a_prospect()
        {
            var first = await Directory().SaveAsync(NewCustomer());
            var second = await Directory().SaveAsync(NewCustomer("Beta Stores", null));

            var a = (await Directory().GetAsync(first))!;
            Assert.Equal("CUS-00001", a.Code);
            Assert.Equal("CUS-00002", (await Directory().GetAsync(second))!.Code);
            Assert.Equal(CustomerStage.Prospect, a.Stage);
            Assert.Equal(2, a.Contacts.Count);
            Assert.Equal("Accounts", a.Contacts.Single(c => c.IsPrimary).Name);
            Assert.NotEqual(Guid.Empty, a.ClientId);
            Assert.Empty(CustomerParties().Where(p => p.SalesCustomerId != null));
        }

        [Fact]
        public async Task Needs_the_manage_permission() =>
            await Refused(() => Directory(new TestUser("viewer", SalesPermissions.CustomerManage)).SaveAsync(NewCustomer()), "permission");

        [Fact]
        public async Task The_same_phone_is_refused_unless_confirmed()
        {
            await Directory().SaveAsync(NewCustomer());
            // Typed differently, same digits.
            var again = NewCustomer("Acme Two", "880-1711-555666");
            await Refused(() => Directory().SaveAsync(again), "already used by CUS-00001 Acme Traders");

            Assert.Single(await Directory().FindByPhoneAsync("8801711555666"));
            again.AllowDuplicatePhone = true;
            await Directory().SaveAsync(again);
            Assert.Equal(2, (await Directory().FindByPhoneAsync("+880 1711 555666")).Count);
        }

        [Fact]
        public async Task Editing_without_changing_the_phone_does_not_ask_again()
        {
            var id = await Directory().SaveAsync(NewCustomer());
            await Directory().SaveAsync(new CustomerEditDto { Name = "Acme Twin", Phone = "01711555666", AllowDuplicatePhone = true });
            var edit = (await Directory().GetForEditAsync(id))!;
            edit.Notes = "good payer";
            await Directory().SaveAsync(edit);
            Assert.Equal("good payer", (await Directory().GetAsync(id))!.Notes);
        }

        [Fact]
        public async Task The_walk_in_customer_keeps_its_code_stays_active_and_is_never_promoted()
        {
            var id = WalkInId();
            var edit = (await Directory().GetForEditAsync(id))!;
            edit.Code = "OTHER";
            edit.Name = "Counter customer";
            await Directory().SaveAsync(edit);
            Assert.Equal(Customer.WalkInCode, (await Directory().GetAsync(id))!.Code);

            await Refused(() => Directory().SetActiveAsync(id, false), "cannot be deactivated");
            await Refused(() => PromoteAsync(id), "only buy for cash");
            Assert.Equal(CustomerStage.Prospect, (await Directory().GetAsync(id))!.Stage);
        }

        [Fact]
        public async Task Promotion_creates_one_accounting_customer_on_the_receivable_account()
        {
            var id = await Directory().SaveAsync(NewCustomer());
            var partyId = await PromoteAsync(id);
            Assert.Equal(partyId, await PromoteAsync(id));   // idempotent

            var party = Assert.Single(CustomerParties(), p => p.SalesCustomerId == id);
            Assert.Equal(partyId, party.Id);
            Assert.Equal("CUS-00001", party.Code);
            Assert.Equal("Accounts Receivable", party.ControlAccount!.Name);
            Assert.Equal(10000, party.CreditLimit);
            Assert.Equal("Accounts", party.ContactPerson);
            Assert.Equal("BIN-9", party.Bin);

            var details = (await Directory().GetAsync(id))!;
            Assert.Equal(CustomerStage.Customer, details.Stage);
            Assert.Equal(partyId, details.AccountingPartyId);
            Assert.NotNull(details.BecameCustomerAt);
        }

        [Fact]
        public async Task Promotion_takes_another_code_when_accounting_already_uses_it()
        {
            var dto = NewCustomer();
            dto.Code = "C1";   // the hand-made Accounting customer's code
            var id = await Directory().SaveAsync(dto);
            await PromoteAsync(id);
            Assert.Equal("C1-2", CustomerParties().Single(p => p.SalesCustomerId == id).Code);
        }

        [Fact]
        public async Task An_inactive_customer_is_not_promoted()
        {
            var id = await Directory().SaveAsync(NewCustomer());
            await Directory().SetActiveAsync(id, false);
            await Refused(() => PromoteAsync(id), "inactive");
        }

        [Fact]
        public async Task Promotion_is_refused_when_accounting_cannot_choose_the_receivable_account()
        {
            using (var db = Db())
            {
                var receivable = db.Set<A.Entities.Account>().Single(a => a.Name == "Accounts Receivable");
                var parent = db.Set<A.Entities.Account>().Single(a => a.Id == receivable.ParentId);
                var second = A.Entities.Account.CreateChild(parent, "AR2", "Other receivables", false);
                second.SetFlags(false, false, true, null);
                db.Add(second);
                db.SaveChanges();
            }
            var id = await Directory().SaveAsync(NewCustomer());
            await Refused(() => PromoteAsync(id), "DefaultReceivableControlAccountCode");
            Assert.Equal(CustomerStage.Prospect, (await Directory().GetAsync(id))!.Stage);

            await PromoteAsync(id, new A.Services.AccountingOptions { DefaultReceivableControlAccountCode = "AR2" });
            Assert.Equal("AR2", CustomerParties().Single(p => p.SalesCustomerId == id).ControlAccount!.Code);
        }

        [Fact]
        public async Task Without_accounting_promotion_does_nothing()
        {
            var id = await Directory(accounting: false).SaveAsync(NewCustomer());
            Assert.Null(await CustomerPromotion.EnsureAsync(Uow(), null, id, "seller"));
            Assert.Equal(CustomerStage.Prospect, (await Directory().GetAsync(id))!.Stage);
        }

        [Fact]
        public async Task Contact_changes_of_a_customer_reach_accounting()
        {
            var id = await Directory().SaveAsync(NewCustomer());
            await PromoteAsync(id);
            var edit = (await Directory().GetForEditAsync(id))!;
            edit.Name = "Acme Traders Ltd";
            edit.Email = "acme@example.com";
            edit.CreditLimit = 99;   // not copied: Accounting owns it once the party exists
            await Directory().SaveAsync(edit);

            var party = CustomerParties().Single(p => p.SalesCustomerId == id);
            Assert.Equal("Acme Traders Ltd", party.Name);
            Assert.Equal("acme@example.com", party.Email);
            Assert.Equal(10000, party.CreditLimit);
        }

        [Fact]
        public async Task A_crm_company_without_a_party_is_added_as_a_prospect_and_promoted_with_its_crm_link()
        {
            var id = await Directory().AddFromCrmAsync(NewCrmId);
            Assert.Equal(id, await Directory().AddFromCrmAsync(NewCrmId));   // once only

            var c = (await Directory().GetAsync(id))!;
            Assert.Equal("New Lead Ltd", c.Name);
            Assert.Equal(NewCrmId, c.CrmCompanyId);
            Assert.Equal(CustomerStage.Prospect, c.Stage);
            Assert.Equal("Sara", Assert.Single(c.Contacts).Name);
            Assert.Equal("01911-333333", c.Phone);

            await PromoteAsync(id);
            // The party carries the CRM link, so CRM marking the company won later finds it instead of making another.
            var party = CustomerParties().Single(p => p.SalesCustomerId == id);
            Assert.Equal(NewCrmId, party.CrmCompanyId);
        }

        [Fact]
        public async Task A_won_crm_company_is_linked_to_the_party_crm_already_made()
        {
            var id = await Directory().AddFromCrmAsync(WonCrmId);
            var c = (await Directory().GetAsync(id))!;
            Assert.Equal(CustomerStage.Customer, c.Stage);

            var won = CustomerParties().Single(p => p.CrmCompanyId == WonCrmId);
            Assert.Equal(id, won.SalesCustomerId);
            Assert.Equal(won.Id, c.AccountingPartyId);
            Assert.Equal(2, CustomerParties().Count);   // no new party
        }

        [Fact]
        public async Task Crm_search_shows_which_companies_are_already_in_the_directory()
        {
            var id = await Directory().AddFromCrmAsync(NewCrmId);
            var found = await Directory().SearchCrmAsync(null);
            Assert.Equal(id, found.Single(f => f.CrmCompanyId == NewCrmId).CustomerId);
            Assert.Null(found.Single(f => f.CrmCompanyId == WonCrmId).CustomerId);
            Assert.Empty(await Directory(crm: false).SearchCrmAsync(null));
            await Refused(() => Directory(crm: false).AddFromCrmAsync(NewCrmId), "CRM module is not available");
        }

        [Fact]
        public async Task Import_brings_accounting_customers_in_and_links_a_prospect_of_the_same_crm_company()
        {
            var prospect = await Directory().SaveAsync(NewCustomer("Won Co (typed by hand)", null));
            // A prospect for the won CRM company, made before the import: give it the CRM link directly.
            using (var db = Db())
            {
                db.Set<Customer>().Single(c => c.Id == prospect).LinkCrm(WonCrmId, "test");
                db.SaveChanges();
            }

            var result = await Directory().ImportFromAccountingAsync();
            Assert.Equal(1, result.Imported);   // the hand-made one
            Assert.Equal(1, result.Linked);     // the won one, to the existing prospect
            Assert.Empty(result.Messages);

            var all = await Directory().ListAsync(null, null, includeInactive: true);
            var imported = all.Single(c => c.Name == "Hand Made Ltd");
            Assert.Equal("C1", imported.Code);
            Assert.Equal(CustomerStage.Customer, imported.Stage);
            var details = (await Directory().GetAsync(imported.Id))!;
            Assert.Equal(5000, details.CreditLimit);
            Assert.Equal(15, details.PaymentTermsDays);
            Assert.Equal(CustomerStage.Customer, (await Directory().GetAsync(prospect))!.Stage);
            Assert.All(CustomerParties(), p => Assert.NotNull(p.SalesCustomerId));

            var again = await Directory().ImportFromAccountingAsync();
            Assert.Equal((0, 0, 2), (again.Imported, again.Linked, again.Skipped));
        }

        [Fact]
        public async Task Lists_filter_by_stage_and_find_by_phone_digits()
        {
            var a = await Directory().SaveAsync(NewCustomer());
            await Directory().SaveAsync(NewCustomer("Beta Stores", "01999-888777"));
            await PromoteAsync(a);

            var customers = await Directory().ListAsync(null, CustomerStage.Customer, false);
            Assert.Equal("Acme Traders", Assert.Single(customers).Name);
            var all = await Directory().ListAsync(null, null, false);
            Assert.True(all.First().IsWalkIn);   // the walk-in customer comes first
            Assert.Equal("Beta Stores", Assert.Single(await Directory().ListAsync("999 888", null, false)).Name);
        }

        private class FakeCrm : ICrmCustomerQuery
        {
            public List<CrmCustomerDto> Companies { get; } = new();
            public Task<CrmCustomerDto?> GetByIdAsync(int companyId, CancellationToken ct) => Task.FromResult(Companies.FirstOrDefault(c => c.Id == companyId));
            public Task<IReadOnlyList<CrmCustomerDto>> SearchAsync(string? term, int take, CancellationToken ct) =>
                Task.FromResult<IReadOnlyList<CrmCustomerDto>>(Companies.Where(c => term is null || c.Name.Contains(term)).Take(take).ToList());
            public Task<IReadOnlyList<CrmCustomerDto>> GetByIdsAsync(IEnumerable<int> ids, CancellationToken ct) =>
                Task.FromResult<IReadOnlyList<CrmCustomerDto>>(Companies.Where(c => ids.Contains(c.Id)).ToList());
            public Task<IReadOnlyList<CrmCustomerDto>> ListCustomersAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<CrmCustomerDto>>(Companies);
        }

        private class Accountant : A.Services.IAccountingUserContext
        {
            public Guid? UserId => Guid.Empty;
            public string? UserName => "accountant";
            public int? CompanyId => null;
            public string? IpAddress => null;
            public string CorrelationId => "tests";
            public bool HasPermission(string permission) => true;
        }
    }
}
