using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Services;
using Xunit;

namespace Erp.Modules.Accounting.Tests
{
    public class AllocationTests
    {
        private static readonly Account AssetRoot = Account.CreateRoot(null, "1", "Assets", AccountType.Asset);

        private static Party Customer(int id)
        {
            var control = Account.CreateChild(AssetRoot, "101", "Receivables", isGroup: false);
            control.SetFlags(false, false, true, null);
            typeof(Account).BaseType!.GetProperty(nameof(Account.Id))!.SetValue(control, 100);
            var p = Party.Create(null, PartyKind.Customer, "C" + id, "Cust " + id, control, "a");
            typeof(Party).BaseType!.GetProperty(nameof(Party.Id))!.SetValue(p, id);
            return p;
        }

        private static Voucher Posted(VoucherType type, IReadOnlyList<VoucherLineInput> lines, string no, DateTime? date = null)
        {
            var v = Voucher.Create(null, type, date ?? new DateTime(2026, 7, 1), null, null, "BDT", 1m, lines, "alice");
            v.Submit("alice");
            v.Approve("bob", false);
            v.MarkPosted(no, 1, "bob");
            return v;
        }

        private static OpenItem Invoice(Party party, decimal amount, string no = "SV-1", DateTime? due = null)
        {
            var lines = PartyVoucherRules.Build(VoucherType.Sales, party.Id, party.ControlAccountId, due ?? new DateTime(2026, 7, 31),
                new[] { new CounterLine(10, amount) });
            var v = Posted(VoucherType.Sales, lines, no);
            return OpenItem.Create(v, party, v.Lines.First(l => l.PartyId != null), isCharge: true, due ?? new DateTime(2026, 7, 31), "bob");
        }

        private static OpenItem Receipt(Party party, decimal amount, string no = "RV-1")
        {
            var lines = PartyVoucherRules.BuildSettlement(VoucherType.Receipt, 1, party.Id, party.ControlAccountId, amount);
            var v = Posted(VoucherType.Receipt, lines, no);
            return OpenItem.Create(v, party, v.Lines.First(l => l.PartyId != null), isCharge: false, v.VoucherDate, "bob");
        }

        [Fact]
        public void A_match_asked_for_by_another_module_keeps_its_source_once()
        {
            var party = Customer(1);
            var a = Allocation.Manual(null, Receipt(party, 300), Invoice(party, 500), 300, new DateTime(2026, 7, 5), "bob");
            a.SetSource("Sales", "MATCH:7");
            Assert.Equal(("Sales", "MATCH:7", true), (a.SourceModule, a.SourceKey, a.IsApplied));
            Assert.Throws<AccountingDomainException>(() => a.SetSource("Sales", "MATCH:8"));
            Assert.Throws<AccountingDomainException>(() => Allocation.Manual(null, Receipt(party, 300), Invoice(party, 500), 300, DateTime.Today, "b").SetSource(" ", "x"));
        }

        [Fact]
        public void Open_item_takes_the_amount_from_the_party_line()
        {
            var item = Invoice(Customer(1), 500);
            Assert.Equal(500m, item.OriginalAmount);
            Assert.Equal(500m, item.OutstandingAmount);
            Assert.True(item.IsCharge);
            Assert.Equal("SV-1", item.VoucherNo);
        }

        [Fact]
        public void Open_item_needs_a_voucher_number()
        {
            var lines = PartyVoucherRules.Build(VoucherType.Sales, 1, 100, DateTime.Today, new[] { new CounterLine(10, 5) });
            var v = Voucher.Create(null, VoucherType.Sales, DateTime.Today, null, null, "BDT", 1m, lines, "alice");
            Assert.Throws<AccountingDomainException>(() => OpenItem.Create(v, Customer(1), v.Lines.First(l => l.PartyId != null), true, DateTime.Today, "a"));
        }

        [Fact]
        public void Status_moves_through_open_partial_paid_and_overdue()
        {
            var item = Invoice(Customer(1), 100, due: new DateTime(2026, 7, 31));
            Assert.Equal(ItemStatus.Open, item.StatusAt(new DateTime(2026, 7, 31)));
            Assert.Equal(ItemStatus.Overdue, item.StatusAt(new DateTime(2026, 8, 1)));
            item.Allocate(40);
            Assert.Equal(ItemStatus.PartiallyPaid, item.StatusAt(new DateTime(2026, 7, 15)));
            item.Allocate(60);
            Assert.Equal(ItemStatus.Paid, item.StatusAt(new DateTime(2026, 9, 1)));
        }

        [Fact]
        public void A_credit_is_never_overdue()
        {
            var credit = Receipt(Customer(1), 100);
            Assert.False(credit.IsCharge);
            Assert.Equal(ItemStatus.Open, credit.StatusAt(new DateTime(2030, 1, 1)));
        }

        [Fact]
        public void Item_cannot_be_over_allocated_or_released_beyond_what_was_allocated()
        {
            var item = Invoice(Customer(1), 100);
            Assert.Throws<AccountingDomainException>(() => item.Allocate(100.01m));
            Assert.Throws<AccountingDomainException>(() => item.Allocate(0));
            item.Allocate(30);
            Assert.Equal(70m, item.OutstandingAmount);
            Assert.Throws<AccountingDomainException>(() => item.Release(31));
            item.Release(30);
            Assert.Equal(100m, item.OutstandingAmount);
        }

        [Fact]
        public void Applying_moves_the_amount_on_both_items()
        {
            var party = Customer(1);
            var charge = Invoice(party, 100);
            var credit = Receipt(party, 60);
            var a = Allocation.Manual(null, credit, charge, 60, new DateTime(2026, 7, 5), "bob");

            Assert.True(a.IsApplied);
            Assert.Equal(40m, charge.OutstandingAmount);
            Assert.Equal(0m, credit.OutstandingAmount);
            Assert.Equal(new DateTime(2026, 7, 5), a.AppliedOn);
        }

        [Fact]
        public void Applying_fails_atomically_enough_to_reject_bad_pairs()
        {
            var charge = Invoice(Customer(1), 100);
            var credit = Receipt(Customer(2), 100, "RV-2");
            Assert.Throws<AccountingDomainException>(() => Allocation.Manual(null, credit, charge, 10, DateTime.Today, "a")); // other party

            var sameParty = Customer(1);
            var c1 = Invoice(sameParty, 100, "SV-2");
            var c2 = Invoice(sameParty, 100, "SV-3");
            Assert.Throws<AccountingDomainException>(() => Allocation.Manual(null, c1, c2, 10, DateTime.Today, "a")); // charge to charge
            var r = Receipt(sameParty, 50, "RV-3");
            Assert.Throws<AccountingDomainException>(() => Allocation.Manual(null, r, c1, 80, DateTime.Today, "a")); // more than the credit holds
        }

        [Fact]
        public void An_allocation_cannot_be_applied_twice()
        {
            var party = Customer(1);
            var charge = Invoice(party, 100);
            var credit = Receipt(party, 100);
            var a = Allocation.Manual(null, credit, charge, 50, DateTime.Today, "a");
            Assert.Throws<AccountingDomainException>(() => a.Apply(credit, charge, DateTime.Today));
        }

        [Fact]
        public void Intended_allocation_changes_no_balance_until_applied()
        {
            var party = Customer(1);
            var charge = Invoice(party, 100);
            var credit = Receipt(party, 100);
            var intent = Allocation.Intend(null, 5, 1, 70, "alice");

            Assert.False(intent.IsApplied);
            Assert.Equal(100m, charge.OutstandingAmount);
            intent.Apply(credit, charge, DateTime.Today);
            Assert.Equal(30m, charge.OutstandingAmount);
            Assert.Equal(30m, credit.OutstandingAmount);
        }

        [Fact]
        public void Intent_needs_a_positive_amount() =>
            Assert.Throws<AccountingDomainException>(() => Allocation.Intend(null, 1, 1, 0, "a"));

        [Fact]
        public void Unapply_restores_both_items_and_retires_the_row()
        {
            var party = Customer(1);
            var charge = Invoice(party, 100);
            var credit = Receipt(party, 100);
            var a = Allocation.Manual(null, credit, charge, 100, DateTime.Today, "a");

            a.Unapply(credit, charge);

            Assert.False(a.IsApplied);
            Assert.True(a.IsDeleted);
            Assert.Equal(100m, charge.OutstandingAmount);
            Assert.Equal(100m, credit.OutstandingAmount);
            Assert.Throws<AccountingDomainException>(() => a.Unapply(credit, charge));
        }
    }
}
