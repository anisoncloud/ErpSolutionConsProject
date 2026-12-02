using Erp.Core.Contracts.Accounting;
using Erp.Core.Contracts.Crm;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Services;
using Xunit;

namespace Erp.Modules.Accounting.Tests
{
    public class CustomerPartyTests
    {
        private static readonly Account AssetRoot = Account.CreateRoot(null, "1", "Assets", AccountType.Asset);

        private static Account Control()
        {
            var a = Account.CreateChild(AssetRoot, "101", "Receivables", isGroup: false);
            a.SetFlags(false, false, true, null);
            return a;
        }

        private static Party Customer(string code, string name) => Party.Create(null, PartyKind.Customer, code, name, Control(), "alice");
        private static CrmCustomerDto Crm(int id, string name, bool active = true) => new(id, name, "Dhaka", "0171", "a@b.com", active, "Rahim");

        [Fact]
        public void New_company_is_created()
        {
            var d = CustomerPartyMatcher.Decide(Crm(1, "Acme Ltd"), new List<Party> { Customer("C1", "Other") });
            Assert.Equal(EnsurePartyOutcome.Created, d.Outcome);
            Assert.Null(d.Party);
        }

        [Fact]
        public void Already_linked_company_is_found_by_crm_id_even_if_the_name_changed()
        {
            var p = Customer("C1", "Old name");
            p.LinkCrm(7, "alice");
            var d = CustomerPartyMatcher.Decide(Crm(7, "New name"), new List<Party> { p });
            Assert.Equal(EnsurePartyOutcome.AlreadyExisted, d.Outcome);
            Assert.Same(p, d.Party);
        }

        [Fact]
        public void Single_name_match_is_linked_ignoring_case_spaces_and_dots()
        {
            var p = Customer("C1", "Acme Ltd.");
            var d = CustomerPartyMatcher.Decide(Crm(2, "ACME  ltd"), new List<Party> { p });
            Assert.Equal(EnsurePartyOutcome.Linked, d.Outcome);
            Assert.Same(p, d.Party);
        }

        [Fact]
        public void Several_name_matches_need_review_and_nothing_is_chosen()
        {
            var d = CustomerPartyMatcher.Decide(Crm(2, "Acme"), new List<Party> { Customer("C1", "Acme"), Customer("C2", "acme") });
            Assert.Equal(EnsurePartyOutcome.NeedsReview, d.Outcome);
            Assert.Null(d.Party);
            Assert.Contains("C1", d.Message);
            Assert.Contains("C2", d.Message);
        }

        [Fact]
        public void A_party_already_linked_to_another_company_is_not_a_name_match()
        {
            var p = Customer("C1", "Acme");
            p.LinkCrm(1, "alice");
            var d = CustomerPartyMatcher.Decide(Crm(2, "Acme"), new List<Party> { p });
            Assert.Equal(EnsurePartyOutcome.Created, d.Outcome);
        }

        [Fact]
        public void Link_is_idempotent_and_refuses_a_second_company()
        {
            var p = Customer("C1", "Acme");
            p.LinkCrm(5, "alice");
            p.LinkCrm(5, "alice");
            Assert.Equal(5, p.CrmCompanyId);
            Assert.Throws<AccountingDomainException>(() => p.LinkCrm(6, "alice"));
        }

        [Fact]
        public void Only_customers_can_link()
        {
            var liab = Account.CreateRoot(null, "2", "Liabilities", AccountType.Liability);
            var c = Account.CreateChild(liab, "201", "Payables", isGroup: false);
            c.SetFlags(false, false, true, null);
            var supplier = Party.Create(null, PartyKind.Supplier, "S1", "Sup", c, "alice");
            Assert.Throws<AccountingDomainException>(() => supplier.LinkCrm(1, "alice"));
        }

        [Fact]
        public void Crm_contact_update_leaves_financial_fields_alone_and_is_idempotent()
        {
            var control = Control();
            var p = Party.Create(null, PartyKind.Customer, "C1", "Acme", control, "alice");
            p.Update("C1", "Acme", control, null, null, null, null, "TIN1", "BIN1", 5000m, 45, "alice", hasDocuments: true);

            Assert.True(p.ApplyCrmContact("Acme Limited", "Rahim", "0171", "a@b.com", "Dhaka", "crm"));
            Assert.Equal("Acme Limited", p.Name);
            Assert.Equal("Rahim", p.ContactPerson);
            Assert.Equal(5000m, p.CreditLimit);
            Assert.Equal(45, p.PaymentTermsDays);
            Assert.Equal("TIN1", p.Tin);
            Assert.Equal("BIN1", p.Bin);
            Assert.Equal(control.Id, p.ControlAccountId);

            Assert.False(p.ApplyCrmContact("Acme Limited", "Rahim", "0171", "a@b.com", "Dhaka", "crm"));
        }

        [Fact]
        public void Blank_crm_values_do_not_wipe_existing_contact_details()
        {
            var control = Control();
            var p = Party.Create(null, PartyKind.Customer, "C1", "Acme", control, "alice");
            p.Update("C1", "Acme", control, "Karim", "0199", "x@y.com", "Chittagong", null, null, 0, 30, "alice", hasDocuments: false);

            p.ApplyCrmContact("Acme", null, "  ", null, "", "crm");

            Assert.Equal("Karim", p.ContactPerson);
            Assert.Equal("0199", p.Phone);
            Assert.Equal("x@y.com", p.Email);
            Assert.Equal("Chittagong", p.Address);
        }

        [Fact]
        public void Crm_contact_update_validates_the_name()
        {
            var p = Customer("C1", "Acme");
            Assert.Throws<AccountingDomainException>(() => p.ApplyCrmContact(" ", null, null, null, null, "crm"));
            Assert.Throws<AccountingDomainException>(() => p.ApplyCrmContact(new string('x', 151), null, null, null, null, "crm"));
        }
    }
}
