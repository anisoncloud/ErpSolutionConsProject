using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Services;
using Xunit;

namespace Erp.Modules.Accounting.Tests
{
    public class TaxTests
    {
        private static readonly ITaxPolicy Policy = new BangladeshTaxPolicy();
        private static readonly DateTime Day = new(2026, 8, 10);
        private static readonly Account Liab = Account.CreateRoot(null, "2", "Liabilities", AccountType.Liability);
        private static readonly Account Asset = Account.CreateRoot(null, "1", "Assets", AccountType.Asset);

        private static Account Ledger(Account root, int id)
        {
            var a = Account.CreateChild(root, root.Code + id, "Tax " + id, isGroup: false);
            typeof(Account).BaseType!.GetProperty(nameof(Account.Id))!.SetValue(a, id);
            return a;
        }

        private static TaxCode Code(string code, TaxKind kind, decimal rate, bool mapped = true, TaxRounding rounding = TaxRounding.Nearest,
            DateTime? from = null, DateTime? to = null)
        {
            var owed = kind is TaxKind.OutputVat or TaxKind.Tds or TaxKind.Vds;
            var t = TaxCode.Create(null, code, code, kind, rate, from ?? new DateTime(2026, 1, 1), to,
                mapped ? Ledger(owed ? Liab : Asset, owed ? 200 + (int)kind : 100 + (int)kind) : null, rounding, null, "a");
            typeof(TaxCode).BaseType!.GetProperty(nameof(TaxCode.Id))!.SetValue(t, (int)kind * 10);
            return t;
        }

        private static (decimal, TaxCode?) L(decimal amount, TaxCode? vat = null) => (amount, vat);

        // ---- the code itself ----

        [Theory]
        [InlineData(TaxRounding.Nearest, 10.005, 15, 1.50)]   // 1.50075 -> 1.50
        [InlineData(TaxRounding.Nearest, 0.10, 5, 0.01)]      // 0.005 -> half away from zero
        [InlineData(TaxRounding.Up, 10.01, 15, 1.51)]         // 1.5015 -> 1.51
        [InlineData(TaxRounding.Down, 10.09, 15, 1.51)]       // 1.5135 -> 1.51
        public void Rounding_rule_is_applied(TaxRounding rounding, double amount, double rate, double expected) =>
            Assert.Equal((decimal)expected, Code("X", TaxKind.OutputVat, (decimal)rate, rounding: rounding).Compute((decimal)amount));

        [Fact]
        public void Effective_dates_bound_the_code()
        {
            var t = Code("X", TaxKind.OutputVat, 15, from: new DateTime(2026, 7, 1), to: new DateTime(2026, 12, 31));
            Assert.False(t.IsEffectiveOn(new DateTime(2026, 6, 30)));
            Assert.True(t.IsEffectiveOn(new DateTime(2026, 7, 1)));
            Assert.True(t.IsEffectiveOn(new DateTime(2026, 12, 31, 18, 0, 0)));
            Assert.False(t.IsEffectiveOn(new DateTime(2027, 1, 1)));
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(100.5)]
        [InlineData(5.00001)]
        public void Rate_must_be_a_sane_percentage(double rate) =>
            Assert.Throws<AccountingDomainException>(() => Code("X", TaxKind.OutputVat, (decimal)rate));

        [Fact]
        public void Zero_rate_is_allowed_and_dates_must_be_ordered()
        {
            Assert.Equal(0m, Code("Z", TaxKind.OutputVat, 0).Compute(1000));
            Assert.Throws<AccountingDomainException>(() => Code("X", TaxKind.OutputVat, 5, from: new DateTime(2026, 5, 1), to: new DateTime(2026, 4, 1)));
        }

        [Fact]
        public void Ledger_side_must_match_the_kind()
        {
            Assert.Throws<AccountingDomainException>(() =>
                TaxCode.Create(null, "X", "X", TaxKind.OutputVat, 15, Day, null, Ledger(Asset, 300), TaxRounding.Nearest, null, "a"));
            Assert.Throws<AccountingDomainException>(() =>
                TaxCode.Create(null, "X", "X", TaxKind.InputVat, 15, Day, null, Ledger(Liab, 301), TaxRounding.Nearest, null, "a"));
        }

        [Fact]
        public void Deductions_are_ait_tds_and_vds_only()
        {
            Assert.False(Code("a", TaxKind.OutputVat, 1).IsDeduction);
            Assert.False(Code("b", TaxKind.InputVat, 1).IsDeduction);
            Assert.True(Code("c", TaxKind.Ait, 1).IsDeduction);
            Assert.True(Code("d", TaxKind.Tds, 1).IsDeduction);
            Assert.True(Code("e", TaxKind.Vds, 1).IsDeduction);
        }

        // ---- calculator ----

        [Fact]
        public void Vat_is_computed_per_line_and_grouped_by_code()
        {
            var vat = Code("V", TaxKind.OutputVat, 15);
            var r = TaxCalculator.Compute(Policy, VoucherType.Sales, Day, new[] { L(10.03m, vat), L(10.03m, vat), L(50m) }, null);

            var line = Assert.Single(r);
            Assert.Equal(20.06m, line.Base);
            Assert.Equal(3.00m, line.Amount); // 1.5045 -> 1.50 per line (not 3.01 from rounding the total), so printed lines add up
        }

        [Fact]
        public void Withholding_is_taken_once_on_the_whole_net_amount()
        {
            var vat = Code("IV", TaxKind.InputVat, 15);
            var tds = Code("T", TaxKind.Tds, 10);
            var r = TaxCalculator.Compute(Policy, VoucherType.Purchase, Day, new[] { L(600m, vat), L(400m) }, tds);

            Assert.Equal(2, r.Count);
            Assert.Equal(90m, r.Single(x => x.Code.Kind == TaxKind.InputVat).Amount);
            var w = r.Single(x => x.Code.Kind == TaxKind.Tds);
            Assert.Equal(1000m, w.Base);
            Assert.Equal(100m, w.Amount);
        }

        [Fact]
        public void No_taxes_means_no_results() =>
            Assert.Empty(TaxCalculator.Compute(Policy, VoucherType.Sales, Day, new[] { L(100m) }, null));

        [Fact]
        public void Policy_rejects_the_wrong_kind_for_the_document()
        {
            Assert.Throws<AccountingDomainException>(() =>
                TaxCalculator.Compute(Policy, VoucherType.Sales, Day, new[] { L(100m, Code("IV", TaxKind.InputVat, 15)) }, null));
            Assert.Throws<AccountingDomainException>(() =>
                TaxCalculator.Compute(Policy, VoucherType.Purchase, Day, new[] { L(100m) }, Code("A", TaxKind.Ait, 5)));
            Assert.Throws<AccountingDomainException>(() =>
                TaxCalculator.Compute(Policy, VoucherType.Sales, Day, new[] { L(100m) }, Code("V", TaxKind.OutputVat, 15)));   // VAT as withholding
            Assert.Throws<AccountingDomainException>(() =>
                TaxCalculator.Compute(Policy, VoucherType.Sales, Day, new[] { L(100m, Code("A", TaxKind.Ait, 5)) }, null));    // deduction as VAT
        }

        [Fact]
        public void Code_must_be_active_effective_and_mapped()
        {
            var inactive = Code("V", TaxKind.OutputVat, 15);
            inactive.SetActive(false, "a");
            Assert.Throws<AccountingDomainException>(() => TaxCalculator.Compute(Policy, VoucherType.Sales, Day, new[] { L(100m, inactive) }, null));
            var future = Code("V", TaxKind.OutputVat, 15, from: new DateTime(2027, 1, 1));
            Assert.Throws<AccountingDomainException>(() => TaxCalculator.Compute(Policy, VoucherType.Sales, Day, new[] { L(100m, future) }, null));
            var unmapped = Code("V", TaxKind.OutputVat, 15, mapped: false);
            Assert.Throws<AccountingDomainException>(() => TaxCalculator.Compute(Policy, VoucherType.Sales, Day, new[] { L(100m, unmapped) }, null));
        }

        [Fact]
        public void Journals_and_receipts_carry_no_tax()
        {
            Assert.Empty(Policy.AllowedKinds(VoucherType.Journal));
            Assert.Empty(Policy.AllowedKinds(VoucherType.Receipt));
        }

        // ---- the lines it produces ----

        private static void AssertBalanced(IReadOnlyList<VoucherLineInput> lines) =>
            Assert.Equal(lines.Sum(l => l.Debit), lines.Sum(l => l.Credit));

        [Fact]
        public void Sales_with_vat_debits_receivable_for_the_gross_and_credits_vat_payable()
        {
            var vat = Code("V", TaxKind.OutputVat, 15);
            var counters = new[] { new CounterLine(10, 1000, TaxCodeId: vat.Id) };
            var taxes = TaxCalculator.Compute(Policy, VoucherType.Sales, Day, new[] { L(1000m, vat) }, null);
            var lines = PartyVoucherRules.Build(VoucherType.Sales, 7, 100, Day, counters, taxes);

            Assert.Equal(3, lines.Count);
            Assert.Equal(1150m, lines[0].Debit);                 // receivable, party line
            Assert.Equal(1000m, lines[1].Credit);                // income
            var tax = lines[2];
            Assert.True(tax.IsTaxLine);
            Assert.Equal(150m, tax.Credit);                      // VAT payable
            Assert.Equal(1000m, tax.TaxBase);
            Assert.Equal(15m, tax.TaxRate);
            AssertBalanced(lines);
        }

        // ---- VAT as another module charged it (Sales invoices) ----

        [Fact]
        public void Vat_as_charged_is_taken_as_given_with_its_own_rate()
        {
            var vat = Code("V", TaxKind.OutputVat, 15);
            // Sales charged a typed 64.71 on 1,100 (custom VAT), not 165.
            var taxes = TaxCalculator.Charged(Policy, VoucherType.Sales, Day, new (decimal, int?)[] { (600, vat.Id), (500, vat.Id) },
                new[] { new ChargedTax(vat, 1100, 64.71m, 5.8827m) });
            var counters = new[] { new CounterLine(10, 600, TaxCodeId: vat.Id), new CounterLine(11, 500, TaxCodeId: vat.Id) };
            var lines = PartyVoucherRules.Build(VoucherType.Sales, 7, 100, Day, counters, taxes);

            Assert.Equal(1164.71m, lines[0].Debit);
            var tax = Assert.Single(lines, l => l.IsTaxLine);
            Assert.Equal((64.71m, 1100m, 5.8827m), (tax.Credit, tax.TaxBase!.Value, tax.TaxRate!.Value));
            Assert.Equal("V 5.8827%", tax.Narration);
            AssertBalanced(lines);
        }

        [Fact]
        public void Vat_as_charged_must_cover_every_code_on_the_lines_with_the_right_base()
        {
            var vat = Code("V", TaxKind.OutputVat, 15);
            var lines = new (decimal, int?)[] { (1000, vat.Id) };
            Assert.Throws<AccountingDomainException>(() => TaxCalculator.Charged(Policy, VoucherType.Sales, Day, lines, Array.Empty<ChargedTax>()));
            Assert.Throws<AccountingDomainException>(() => TaxCalculator.Charged(Policy, VoucherType.Sales, Day, lines, new[] { new ChargedTax(vat, 999, 150, 15) }));
            Assert.Throws<AccountingDomainException>(() => TaxCalculator.Charged(Policy, VoucherType.Sales, Day, lines, new[] { new ChargedTax(vat, 1000, -1, 15) }));
            Assert.Throws<AccountingDomainException>(() => TaxCalculator.Charged(Policy, VoucherType.Sales, Day, lines, new[] { new ChargedTax(vat, 1000, 150, 101) }));
            // The code is still checked: input VAT does not belong on a sale.
            var input = Code("I", TaxKind.InputVat, 15);
            Assert.Throws<AccountingDomainException>(() => TaxCalculator.Charged(Policy, VoucherType.Sales, Day,
                new (decimal, int?)[] { (1000, input.Id) }, new[] { new ChargedTax(input, 1000, 150, 15) }));
        }

        [Fact]
        public void A_voucher_with_vat_as_charged_cannot_be_edited_in_accounting()
        {
            var lines = PartyVoucherRules.Build(VoucherType.Sales, 7, 100, Day, new[] { new CounterLine(10, 1000) });
            var v = Voucher.Create(null, VoucherType.Sales, Day, null, null, "BDT", 1m, lines, "a");
            v.MarkTaxAsCharged();
            var ex = Assert.Throws<AccountingDomainException>(() => v.UpdateDraft(Day, null, null, "BDT", 1m, lines, "a"));
            Assert.Contains("Delete the draft", ex.Message);
        }

        [Fact]
        public void Purchase_with_input_vat_and_tds_nets_the_payable()
        {
            var vat = Code("IV", TaxKind.InputVat, 15);
            var tds = Code("T", TaxKind.Tds, 10);
            var counters = new[] { new CounterLine(10, 1000, TaxCodeId: vat.Id) };
            var taxes = TaxCalculator.Compute(Policy, VoucherType.Purchase, Day, new[] { L(1000m, vat) }, tds);
            var lines = PartyVoucherRules.Build(VoucherType.Purchase, 7, 100, Day, counters, taxes);

            Assert.Equal(1050m, lines[0].Credit);                              // payable = 1000 + 150 - 100
            Assert.Equal(1000m, lines.Single(l => l.AccountId == 10).Debit);   // expense
            Assert.Equal(150m, lines.Single(l => l.TaxCodeId == vat.Id && l.IsTaxLine).Debit);   // input VAT recoverable
            Assert.Equal(100m, lines.Single(l => l.TaxCodeId == tds.Id && l.IsTaxLine).Credit);  // TDS payable
            AssertBalanced(lines);
        }

        [Fact]
        public void Sales_with_ait_withheld_reduces_the_receivable_and_debits_the_ait_asset()
        {
            var ait = Code("A", TaxKind.Ait, 5);
            var taxes = TaxCalculator.Compute(Policy, VoucherType.Sales, Day, new[] { L(1000m) }, ait);
            var lines = PartyVoucherRules.Build(VoucherType.Sales, 7, 100, Day, new[] { new CounterLine(10, 1000) }, taxes);

            Assert.Equal(950m, lines[0].Debit);
            Assert.Equal(50m, lines.Single(l => l.IsTaxLine).Debit);
            AssertBalanced(lines);
        }

        [Fact]
        public void Credit_note_mirrors_the_invoice_sides()
        {
            var vat = Code("V", TaxKind.OutputVat, 15);
            var taxes = TaxCalculator.Compute(Policy, VoucherType.SalesCreditNote, Day, new[] { L(200m, vat) }, null);
            var lines = PartyVoucherRules.Build(VoucherType.SalesCreditNote, 7, 100, Day, new[] { new CounterLine(10, 200, TaxCodeId: vat.Id) }, taxes);

            Assert.Equal(230m, lines[0].Credit);                          // receivable reduced
            Assert.Equal(30m, lines.Single(l => l.IsTaxLine).Debit);      // output VAT reduced
            AssertBalanced(lines);
        }

        [Fact]
        public void Deduction_larger_than_the_document_is_rejected()
        {
            var tds = Code("T", TaxKind.Tds, 100);
            var taxes = TaxCalculator.Compute(Policy, VoucherType.Purchase, Day, new[] { L(1000m) }, tds);
            Assert.Throws<AccountingDomainException>(() =>
                PartyVoucherRules.Build(VoucherType.Purchase, 7, 100, Day, new[] { new CounterLine(10, 1000) }, taxes));
        }

        [Fact]
        public void Zero_rated_documents_post_no_tax_line()
        {
            var zero = Code("Z", TaxKind.OutputVat, 0);
            var taxes = TaxCalculator.Compute(Policy, VoucherType.Sales, Day, new[] { L(500m, zero) }, null);
            var lines = PartyVoucherRules.Build(VoucherType.Sales, 7, 100, Day, new[] { new CounterLine(10, 500, TaxCodeId: zero.Id) }, taxes);
            Assert.Equal(2, lines.Count);
            AssertBalanced(lines);
        }

        [Fact]
        public void Split_ignores_tax_lines_and_keeps_the_vat_code_on_counters()
        {
            var vat = Code("V", TaxKind.OutputVat, 15);
            var taxes = TaxCalculator.Compute(Policy, VoucherType.Sales, Day, new[] { L(1000m, vat) }, null);
            var lines = PartyVoucherRules.Build(VoucherType.Sales, 7, 100, Day, new[] { new CounterLine(10, 1000, TaxCodeId: vat.Id) }, taxes);

            var split = PartyVoucherRules.Split(lines)!.Value;
            var counter = Assert.Single(split.Counters);
            Assert.Equal(vat.Id, counter.TaxCodeId);
            Assert.Equal(1000m, counter.Amount);
            Assert.Equal(1150m, split.PartyAmount);
        }

        [Fact]
        public void Tax_fields_survive_a_reversal()
        {
            var vat = Code("V", TaxKind.OutputVat, 15);
            var taxes = TaxCalculator.Compute(Policy, VoucherType.Sales, Day, new[] { L(1000m, vat) }, null);
            var lines = PartyVoucherRules.Build(VoucherType.Sales, 7, 100, Day, new[] { new CounterLine(10, 1000, TaxCodeId: vat.Id) }, taxes);
            var v = Voucher.Create(null, VoucherType.Sales, Day, null, null, "BDT", 1m, lines, "alice");
            v.Submit("alice"); v.Approve("bob", false); v.MarkPosted("SV-1", 1, "bob");

            var mirror = v.CreateReversal(Day, "oops", "bob");
            var taxLine = mirror.Lines.Single(l => l.IsTaxLine);
            Assert.Equal(150m, taxLine.Debit);
            Assert.Equal(vat.Id, taxLine.TaxCodeId);
            Assert.Equal(1000m, taxLine.TaxBase);
        }
    }
}
