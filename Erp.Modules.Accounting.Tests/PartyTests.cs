using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Services;
using Xunit;

namespace Erp.Modules.Accounting.Tests
{
    public class PartyTests
    {
        private static readonly Account AssetRoot = Account.CreateRoot(null, "1", "Assets", AccountType.Asset);
        private static readonly Account LiabilityRoot = Account.CreateRoot(null, "2", "Liabilities", AccountType.Liability);

        private static Account Control(Account root, bool control = true)
        {
            var a = Account.CreateChild(root, root.Code + "01", "Control", isGroup: false);
            a.SetFlags(false, false, control, null);
            return a;
        }

        private static Party Customer() => Party.Create(null, PartyKind.Customer, " c001 ", " Acme ", Control(AssetRoot), "alice");

        [Fact]
        public void Create_normalises_code_and_name()
        {
            var p = Customer();
            Assert.Equal("C001", p.Code);
            Assert.Equal("Acme", p.Name);
        }

        [Fact]
        public void Customer_needs_an_asset_control_account_and_supplier_a_liability_one()
        {
            Assert.Throws<AccountingDomainException>(() => Party.Create(null, PartyKind.Customer, "C", "N", Control(LiabilityRoot), "a"));
            Assert.Throws<AccountingDomainException>(() => Party.Create(null, PartyKind.Supplier, "S", "N", Control(AssetRoot), "a"));
            Assert.NotNull(Party.Create(null, PartyKind.Supplier, "S", "N", Control(LiabilityRoot), "a"));
        }

        [Fact]
        public void Non_control_account_is_rejected() =>
            Assert.Throws<AccountingDomainException>(() => Party.Create(null, PartyKind.Customer, "C", "N", Control(AssetRoot, control: false), "a"));

        [Theory]
        [InlineData("", "Name")]
        [InlineData("C1", " ")]
        [InlineData("THIS-CODE-IS-WAY-TOO-LONG", "Name")]
        public void Code_and_name_are_required(string code, string name) =>
            Assert.Throws<AccountingDomainException>(() => Party.Create(null, PartyKind.Customer, code, name, Control(AssetRoot), "a"));

        [Fact]
        public void Update_validates_terms_and_limit()
        {
            var p = Customer();
            var control = Control(AssetRoot);
            Assert.Throws<AccountingDomainException>(() => p.Update("C1", "N", control, null, null, null, null, null, null, -1, 30, "a", false));
            Assert.Throws<AccountingDomainException>(() => p.Update("C1", "N", control, null, null, null, null, null, null, 0, 400, "a", false));
            p.Update("C1", "N", control, " Bob ", "  ", null, null, null, null, 5000, 45, "a", false);
            Assert.Equal("Bob", p.ContactPerson);
            Assert.Null(p.Phone);
            Assert.Equal(new DateTime(2026, 8, 15), p.DueDateFor(new DateTime(2026, 7, 1, 13, 0, 0)));
        }

        [Fact]
        public void Control_account_is_fixed_once_the_party_has_documents()
        {
            var p = Customer();
            var other = Control(AssetRoot); // a different instance; both have Id 0, so give the party a distinct id first
            typeof(Account).GetProperty(nameof(Account.Id))!.SetValue(other, 99);
            Assert.Throws<AccountingDomainException>(() => p.Update("C1", "N", other, null, null, null, null, null, null, 0, 30, "a", hasDocuments: true));
            p.Update("C1", "N", other, null, null, null, null, null, null, 0, 30, "a", hasDocuments: false);
        }

        [Fact]
        public void SetActive_toggles()
        {
            var p = Customer();
            p.SetActive(false, "a");
            Assert.False(p.IsActive);
        }
    }

    public class PartyVoucherRulesTests
    {
        private static CounterLine C(int account, decimal amount) => new(account, amount);

        [Theory]
        [InlineData(VoucherType.Sales, true, false)]   // Dr receivable
        [InlineData(VoucherType.SalesCreditNote, false, true)]
        [InlineData(VoucherType.Purchase, false, true)] // Cr payable
        [InlineData(VoucherType.PurchaseDebitNote, true, false)]
        public void Party_line_direction_follows_the_document(VoucherType type, bool partyDebit, bool partyCredit)
        {
            var lines = PartyVoucherRules.Build(type, 7, 100, new DateTime(2026, 8, 1), new[] { C(10, 60), C(11, 40) });

            Assert.Equal(3, lines.Count);
            var party = lines[0];
            Assert.Equal(7, party.PartyId);
            Assert.Equal(100, party.AccountId);
            Assert.Equal(partyDebit ? 100m : 0m, party.Debit);
            Assert.Equal(partyCredit ? 100m : 0m, party.Credit);
            Assert.Equal(lines.Sum(l => l.Debit), lines.Sum(l => l.Credit));
        }

        [Theory]
        [InlineData(0, 10, 5)]
        [InlineData(7, 0, 5)]
        [InlineData(7, 10, 0)]
        public void Invalid_documents_are_rejected(int party, int account, decimal amount) =>
            Assert.Throws<AccountingDomainException>(() =>
                PartyVoucherRules.Build(VoucherType.Sales, party, 100, DateTime.Today, new[] { C(account, amount) }));

        [Fact]
        public void Document_needs_a_party_type_and_lines()
        {
            Assert.Throws<AccountingDomainException>(() => PartyVoucherRules.Build(VoucherType.Journal, 7, 100, DateTime.Today, new[] { C(10, 5) }));
            Assert.Throws<AccountingDomainException>(() => PartyVoucherRules.Build(VoucherType.Sales, 7, 100, DateTime.Today, Array.Empty<CounterLine>()));
        }

        [Fact]
        public void Receipt_settlement_debits_cash_and_credits_the_customer()
        {
            var lines = PartyVoucherRules.BuildSettlement(VoucherType.Receipt, 1, 7, 100, 250);
            Assert.Equal(250m, lines[0].Debit);
            Assert.Equal(1, lines[0].AccountId);
            Assert.Equal(250m, lines[1].Credit);
            Assert.Equal(7, lines[1].PartyId);
        }

        [Fact]
        public void Payment_settlement_credits_cash_and_debits_the_supplier()
        {
            var lines = PartyVoucherRules.BuildSettlement(VoucherType.Payment, 1, 7, 100, 250);
            Assert.Equal(250m, lines[0].Credit);
            Assert.Equal(250m, lines[1].Debit);
        }

        [Theory]
        [InlineData(0, 7, 5)]
        [InlineData(1, 0, 5)]
        [InlineData(1, 7, 0)]
        public void Invalid_settlements_are_rejected(int cash, int party, decimal amount) =>
            Assert.Throws<AccountingDomainException>(() => PartyVoucherRules.BuildSettlement(VoucherType.Receipt, cash, party, 100, amount));

        [Fact]
        public void Settlement_is_only_for_receipt_and_payment() =>
            Assert.Throws<AccountingDomainException>(() => PartyVoucherRules.BuildSettlement(VoucherType.Sales, 1, 7, 100, 5));

        [Theory]
        [InlineData(VoucherType.Sales, PartyKind.Customer)]
        [InlineData(VoucherType.SalesCreditNote, PartyKind.Customer)]
        [InlineData(VoucherType.Receipt, PartyKind.Customer)]
        [InlineData(VoucherType.Purchase, PartyKind.Supplier)]
        [InlineData(VoucherType.PurchaseDebitNote, PartyKind.Supplier)]
        [InlineData(VoucherType.Payment, PartyKind.Supplier)]
        public void Kind_follows_the_voucher_type(VoucherType type, PartyKind kind) => Assert.Equal(kind, PartyVoucherRules.KindFor(type));

        [Fact]
        public void Charge_direction_depends_on_kind()
        {
            Assert.True(PartyVoucherRules.IsCharge(PartyKind.Customer, 10, 0));
            Assert.False(PartyVoucherRules.IsCharge(PartyKind.Customer, 0, 10));
            Assert.True(PartyVoucherRules.IsCharge(PartyKind.Supplier, 0, 10));
            Assert.False(PartyVoucherRules.IsCharge(PartyKind.Supplier, 10, 0));
        }

        [Fact]
        public void Split_recovers_what_Build_made()
        {
            var due = new DateTime(2026, 9, 1);
            var lines = PartyVoucherRules.Build(VoucherType.Purchase, 7, 100, due, new[] { C(10, 60), C(11, 40) });
            var split = PartyVoucherRules.Split(lines)!.Value;

            Assert.Equal(7, split.PartyId);
            Assert.Equal(due, split.DueDate);
            Assert.Equal(100m, split.PartyAmount);
            Assert.Equal(new[] { 10, 11 }, split.Counters.Select(c => c.AccountId));
            Assert.Null(split.OtherAccountId);
        }

        [Fact]
        public void Split_of_a_settlement_exposes_the_cash_account()
        {
            var split = PartyVoucherRules.Split(PartyVoucherRules.BuildSettlement(VoucherType.Receipt, 1, 7, 100, 80))!.Value;
            Assert.Equal(1, split.OtherAccountId);
        }

        [Fact]
        public void Split_of_a_plain_voucher_is_null() =>
            Assert.Null(PartyVoucherRules.Split(new[] { new VoucherLineInput(1, 5, 0), new VoucherLineInput(2, 0, 5) }));

        [Fact]
        public void Counters_may_not_be_control_or_cash_accounts()
        {
            var root = Account.CreateRoot(null, "1", "Assets", AccountType.Asset);
            Account Leaf(bool control, bool cash)
            {
                var a = Account.CreateChild(root, "1" + (control ? "1" : "2") + (cash ? "1" : "2"), "A", isGroup: false);
                a.SetFlags(false, cash, control, null);
                return a;
            }
            Assert.Throws<AccountingDomainException>(() => PartyVoucherRules.ValidateCounters(new[] { Leaf(true, false) }));
            Assert.Throws<AccountingDomainException>(() => PartyVoucherRules.ValidateCounters(new[] { Leaf(false, true) }));
            PartyVoucherRules.ValidateCounters(new[] { Leaf(false, false) });
        }
    }
}
