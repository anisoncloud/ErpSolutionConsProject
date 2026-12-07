using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;

namespace Erp.Modules.Accounting.Services
{
    /// <summary>
    /// Rules for customer and supplier documents. The receivable/payable line carries the party and posts to the party's
    /// control account; the counter lines are ordinary accounts on the opposite side.
    /// Sales: Dr receivable / Cr counters. Sales credit note: Dr counters / Cr receivable.
    /// Purchase: Dr counters / Cr payable. Purchase debit note: Dr payable / Cr counters.
    /// Receipt from a customer: Dr cash/bank / Cr receivable. Payment to a supplier: Dr payable / Cr cash/bank.
    /// </summary>
    public static class PartyVoucherRules
    {
        public static bool IsPartyDocument(VoucherType t) =>
            t is VoucherType.Sales or VoucherType.Purchase or VoucherType.SalesCreditNote or VoucherType.PurchaseDebitNote;

        /// <summary>Receipts and payments become party settlements when a customer or supplier is chosen.</summary>
        public static bool CanSettle(VoucherType t) => t is VoucherType.Receipt or VoucherType.Payment;

        public static PartyKind KindFor(VoucherType t) =>
            t is VoucherType.Sales or VoucherType.SalesCreditNote or VoucherType.Receipt ? PartyKind.Customer : PartyKind.Supplier;

        /// <summary>True when the receivable/payable line is a debit.</summary>
        private static bool PartyLineIsDebit(VoucherType t) =>
            t is VoucherType.Sales or VoucherType.PurchaseDebitNote or VoucherType.Payment;

        /// <summary>A charge is what the party owes us (customer debit) or what we owe the party (supplier credit).</summary>
        public static bool IsCharge(PartyKind kind, decimal debit, decimal credit) =>
            kind == PartyKind.Customer ? debit > 0 : credit > 0;

        public static IReadOnlyList<VoucherLineInput> Build(VoucherType type, int partyId, int controlAccountId, DateTime dueDate,
            IReadOnlyList<CounterLine> counters, IReadOnlyList<TaxResult>? taxes = null)
        {
            if (!IsPartyDocument(type)) throw new AccountingDomainException($"{type} is not a customer or supplier document.");
            if (partyId <= 0) throw new AccountingDomainException($"Choose the {KindFor(type).ToString().ToLowerInvariant()}.");
            if (counters.Count == 0) throw new AccountingDomainException("Add at least one line.");
            var n = 0;
            foreach (var c in counters)
            {
                n++;
                if (c.AccountId <= 0) throw new AccountingDomainException($"Line {n}: choose an account.");
                if (c.Amount <= 0) throw new AccountingDomainException($"Line {n}: enter an amount greater than zero.");
            }

            taxes ??= Array.Empty<TaxResult>();
            // VAT is added to what the party owes/is owed; withholdings come off it
            var total = counters.Sum(c => c.Amount) + taxes.Where(t => !t.Code.IsDeduction).Sum(t => t.Amount)
                        - taxes.Where(t => t.Code.IsDeduction).Sum(t => t.Amount);
            if (total <= 0) throw new AccountingDomainException("The amount due after tax must be greater than zero.");
            var partyDebit = PartyLineIsDebit(type);
            var lines = new List<VoucherLineInput>
            {
                new(controlAccountId, partyDebit ? total : 0, partyDebit ? 0 : total, null, null, partyId, dueDate)
            };
            foreach (var c in counters)
                lines.Add(partyDebit
                    ? new VoucherLineInput(c.AccountId, 0, c.Amount, c.Narration, c.CostCenter, TaxCodeId: c.TaxCodeId)
                    : new VoucherLineInput(c.AccountId, c.Amount, 0, c.Narration, c.CostCenter, TaxCodeId: c.TaxCodeId));
            foreach (var t in taxes.Where(t => t.Amount > 0))
            {
                // VAT sits on the counter side with the income/expense; a withholding sits on the party's side
                var onDebitSide = t.Code.IsDeduction ? partyDebit : !partyDebit;
                var rate = t.Rate ?? t.Code.RatePercent;
                var name = $"{t.Code.Code} {rate:0.####}%";
                lines.Add(new VoucherLineInput(t.Code.LedgerAccountId!.Value, onDebitSide ? t.Amount : 0, onDebitSide ? 0 : t.Amount,
                    name, null, TaxCodeId: t.Code.Id, TaxBase: t.Base, TaxRate: rate, IsTaxLine: true));
            }
            return lines;
        }

        /// <summary>Receipt or payment with a party: the cash/bank line and one receivable/payable line.</summary>
        public static IReadOnlyList<VoucherLineInput> BuildSettlement(VoucherType type, int cashAccountId, int partyId, int controlAccountId, decimal amount)
        {
            if (!CanSettle(type)) throw new AccountingDomainException($"{type} cannot settle a customer or supplier.");
            if (cashAccountId <= 0) throw new AccountingDomainException("Choose the cash/bank account.");
            if (partyId <= 0) throw new AccountingDomainException($"Choose the {KindFor(type).ToString().ToLowerInvariant()}.");
            if (amount <= 0) throw new AccountingDomainException("Enter an amount greater than zero.");
            var partyDebit = PartyLineIsDebit(type);
            return new List<VoucherLineInput>
            {
                partyDebit ? new(cashAccountId, 0, amount) : new(cashAccountId, amount, 0),
                partyDebit ? new(controlAccountId, amount, 0, null, null, partyId) : new(controlAccountId, 0, amount, null, null, partyId)
            };
        }

        /// <summary>Counter lines must be ordinary accounts: control accounts belong to the party line, cash/bank to receipts and payments.</summary>
        public static void ValidateCounters(IReadOnlyList<Account> counters)
        {
            var n = 0;
            foreach (var a in counters)
            {
                n++;
                if (a.IsControlAccount)
                    throw new AccountingDomainException($"Line {n}: '{a.Code} {a.Name}' is a control account; the receivable/payable line is added automatically.");
                if (a.IsCashAccount || a.IsBankAccount)
                    throw new AccountingDomainException($"Line {n}: '{a.Code} {a.Name}' is a cash/bank account. Record the money with a receipt or payment.");
            }
        }

        /// <summary>Recovers party, due date and counters from stored lines (the line with a party is the receivable/payable line).</summary>
        public static (int PartyId, DateTime? DueDate, decimal PartyAmount, List<CounterLine> Counters, int? OtherAccountId)? Split(IEnumerable<VoucherLineInput> lines)
        {
            var list = lines.ToList();
            var party = list.FirstOrDefault(l => l.PartyId != null);
            if (party is null) return null;
            var others = list.Where(l => !ReferenceEquals(l, party) && !l.IsTaxLine).ToList();
            var amount = party.Debit > 0 ? party.Debit : party.Credit;
            return (party.PartyId!.Value, party.DueDate, amount,
                others.Select(l => new CounterLine(l.AccountId, l.Debit > 0 ? l.Debit : l.Credit, l.Narration, l.CostCenter, l.TaxCodeId)).ToList(),
                others.Count == 1 ? others[0].AccountId : null);
        }
    }
}
