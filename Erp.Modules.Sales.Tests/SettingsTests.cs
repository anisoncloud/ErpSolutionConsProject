using Erp.Core.Contracts.Accounting;
using Erp.Infrastructure.Data;
using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Security;
using Erp.Modules.Sales.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace Erp.Modules.Sales.Tests
{
    /// <summary>Slice 1: settings, document numbers and permissions, on the real UnitOfWork over EF's in-memory database.</summary>
    public class SettingsTests
    {
        private const int Vat15 = 3, InputVat = 4;

        private readonly DbContextOptions<AppDbContext> _options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;

        private UnitOfWork Uow() => new(new AppDbContext(_options));

        private SalesSettingsService Service(TestUser? user = null, bool withAccounting = true) =>
            new(Uow(), user ?? new TestUser("clerk"), withAccounting ? new FakeGateway() : null);

        private static SalesSettingsDto Valid() => new()
        {
            ProductIncomeAccount = "4100", ServiceIncomeAccount = "4200", CostOfSalesAccount = "5100",
            SalesDiscountAccount = "", CashOverShortAccount = "6900", DefaultVatCodeId = Vat15
        };

        private static async Task Refused(Func<Task> action, string contains)
        {
            var ex = await Assert.ThrowsAsync<SalesDomainException>(action);
            Assert.Contains(contains, ex.Message);
        }

        [Fact]
        public async Task Saves_and_reads_back_the_settings()
        {
            var dto = Valid();
            dto.SalesDiscountAccount = " 4900 ";
            await Service().SaveAsync(dto);
            await Service().SaveAsync(dto);   // a second save updates the one row

            var saved = await Service().GetAsync();
            Assert.Equal("4100", saved.ProductIncomeAccount);
            Assert.Equal("4900", saved.SalesDiscountAccount);
            Assert.Equal(Vat15, saved.DefaultVatCodeId);
            using var db = new AppDbContext(_options);
            Assert.Equal(1, await db.Set<SalesSettings>().CountAsync());
        }

        [Fact]
        public async Task The_till_accounts_are_cash_or_bank_accounts_and_the_walk_in_party_an_accounting_customer()
        {
            var parties = new FakeParties(new Erp.Core.Contracts.Accounting.CustomerPartyDto(900, "WALKIN", "Walk-in sales", null, null, null, null, null, null, 0, 0, true, null, null));
            SalesSettingsService Till() => new(Uow(), new TestUser("clerk"), new FakeGateway(), new FakeAccounting(), parties);
            var dto = Valid();
            dto.PosCashAccount = "1110";
            dto.PosCardAccount = " 1120 ";
            dto.PosWalkInPartyId = 900;
            dto.ReceiptHeader = "Acme Shop\nDhaka";
            await Till().SaveAsync(dto);
            var saved = await Till().GetAsync();
            Assert.Equal(("1110", "1120", "", 900, "Acme Shop\nDhaka"), (saved.PosCashAccount, saved.PosCardAccount, saved.PosWalletAccount, saved.PosWalkInPartyId, saved.ReceiptHeader));

            dto.PosWalletAccount = "4100";
            await Refused(() => Till().SaveAsync(dto), "not a cash or bank account");
            dto.PosWalletAccount = "";
            dto.PosWalkInPartyId = 901;
            await Refused(() => Till().SaveAsync(dto), "not an Accounting customer");
            dto.PosWalkInPartyId = 900;
            dto.ReceiptFooter = new string('x', 501);
            await Refused(() => Till().SaveAsync(dto), "500 characters");
        }

        [Fact]
        public async Task Income_accounts_may_be_shared_and_discount_is_optional()
        {
            var dto = Valid();
            dto.ServiceIncomeAccount = dto.ProductIncomeAccount;
            dto.SalesDiscountAccount = null;
            await Service().SaveAsync(dto);
            Assert.Equal("", (await Service().GetAsync()).SalesDiscountAccount);
        }

        [Fact]
        public Task Needs_the_permission() =>
            Refused(() => Service(new TestUser("clerk", SalesPermissions.PostingManage)).SaveAsync(Valid()), "permission");

        [Fact]
        public Task Needs_every_required_account()
        {
            var dto = Valid();
            dto.CostOfSalesAccount = " ";
            return Refused(() => Service().SaveAsync(dto), "Choose every account");
        }

        [Fact]
        public Task Needs_a_default_vat_code()
        {
            var dto = Valid();
            dto.DefaultVatCodeId = null;
            return Refused(() => Service().SaveAsync(dto), "default VAT code");
        }

        [Fact]
        public Task Cost_of_sales_cannot_be_an_income_account()
        {
            var dto = Valid();
            dto.CostOfSalesAccount = "4100";
            return Refused(() => Service().SaveAsync(dto), "cannot also be an income account");
        }

        [Fact]
        public Task Cash_over_short_must_be_its_own_account()
        {
            var dto = Valid();
            dto.CashOverShortAccount = "5100";
            return Refused(() => Service().SaveAsync(dto), "cash over/short");
        }

        [Fact]
        public Task Refuses_an_account_accounting_does_not_offer()
        {
            var dto = Valid();
            dto.SalesDiscountAccount = "9999";
            return Refused(() => Service().SaveAsync(dto), "'9999' cannot be posted to");
        }

        [Fact]
        public Task Refuses_a_vat_code_that_is_not_output_vat()
        {
            var dto = Valid();
            dto.DefaultVatCodeId = InputVat;
            return Refused(() => Service().SaveAsync(dto), "not an active output VAT code");
        }

        [Fact]
        public async Task Without_accounting_settings_read_but_do_not_save()
        {
            var service = Service(withAccounting: false);
            Assert.False(service.Available);
            Assert.Empty(await service.ListAccountsAsync());
            Assert.Empty(await service.ListVatCodesAsync());
            Assert.Equal("", (await service.GetAsync()).ProductIncomeAccount);
            await Refused(() => service.SaveAsync(Valid()), "Accounting is not available");
        }

        [Fact]
        public async Task Document_numbers_run_per_year_and_master_codes_run_on()
        {
            var uow = Uow();
            var today = new DateTime(2026, 12, 7);
            Assert.Equal("INV-2026-0001", await DocumentNumbers.NextAsync(uow, "INV", "INV", today, "t"));
            await uow.SaveChangesAsync();
            Assert.Equal("INV-2026-0002", await DocumentNumbers.NextAsync(uow, "INV", "INV", today, "t"));
            await uow.SaveChangesAsync();
            Assert.Equal("INV-2027-0001", await DocumentNumbers.NextAsync(uow, "INV", "INV", today.AddYears(1), "t"));
            Assert.Equal("SO-2026-0001", await DocumentNumbers.NextAsync(uow, "SO", "SO", today, "t"));
            Assert.Equal("CUS-00001", await DocumentNumbers.NextMasterAsync(uow, "CUS", "CUS", "t"));
            Assert.Equal("CUS-00002", await DocumentNumbers.NextMasterAsync(uow, "CUS", "CUS", "t"));
        }

        [Fact]
        public void Permissions_are_unique_and_admin_does_not_get_self_approval()
        {
            Assert.Equal(SalesPermissions.All.Count, SalesPermissions.All.Distinct().Count());
            Assert.DoesNotContain(SalesPermissions.SelfApprove, SalesPermissions.AdminDefaults);
            Assert.Equal(SalesPermissions.All.Count - 1, SalesPermissions.AdminDefaults.Count());
            Assert.All(SalesPermissions.All, p => Assert.True(p.StartsWith("Sales.") || p.StartsWith("POS.")));
        }

        private class FakeGateway : ISalesAccountingGateway
        {
            public Task<IReadOnlyList<PostingAccountDto>> ListPostingAccountsAsync() =>
                Task.FromResult<IReadOnlyList<PostingAccountDto>>(new[]
                {
                    new PostingAccountDto("4100", "Sales of goods"), new PostingAccountDto("4200", "Sales of services"),
                    new PostingAccountDto("4900", "Sales discounts"), new PostingAccountDto("5100", "Cost of goods sold"),
                    new PostingAccountDto("6900", "Cash over/short")
                });

            // Only output VAT is offered, so the input VAT id (InputVat) is never in this list.
            public Task<IReadOnlyList<SalesTaxCodeDto>> ListSalesTaxCodesAsync() =>
                Task.FromResult<IReadOnlyList<SalesTaxCodeDto>>(new[] { new SalesTaxCodeDto(Vat15, "VAT15", "VAT 15%", 15) });
        }
    }

    /// <summary>Holds every permission except self-approval and those listed.</summary>
    public class TestUser : ISalesUserContext
    {
        private readonly string[] _denied;
        public TestUser(string name, params string[] denied) { UserName = name; _denied = denied; }
        public string? UserName { get; }
        public bool HasPermission(string permission) => permission != SalesPermissions.SelfApprove && !_denied.Contains(permission);
    }
}
