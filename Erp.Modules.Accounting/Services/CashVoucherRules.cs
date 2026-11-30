using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;

namespace Erp.Modules.Accounting.Services
{
    /// <summary>One "other side" line of a receipt, payment or contra.</summary>
    public record CounterLine(int AccountId, decimal Amount, string? Narration = null, string? CostCenter = null, int? TaxCodeId = null);

    /// <summary>
    /// Rules for the simple cash/bank vouchers. They are entered as one cash/bank account plus counter lines and stored
    /// as ordinary balanced journal lines:
    /// Receipt: Dr cash/bank, Cr counters. Payment: Cr cash/bank, Dr counters.
    /// Contra: Cr the "from" cash/bank account, Dr the single "to" cash/bank account.
    /// </summary>
    public static class CashVoucherRules
    {
        public static bool IsCashVoucher(VoucherType type) => type is VoucherType.Receipt or VoucherType.Payment or VoucherType.Contra;

        public static IReadOnlyList<VoucherLineInput> Build(VoucherType type, int cashAccountId, IReadOnlyList<CounterLine> counters)
        {
            if (!IsCashVoucher(type)) throw new AccountingDomainException($"{type} is not a cash/bank voucher type.");
            if (cashAccountId <= 0) throw new AccountingDomainException("Choose the cash/bank account.");
            if (counters.Count == 0) throw new AccountingDomainException("Add at least one line.");
            if (type == VoucherType.Contra && counters.Count != 1)
                throw new AccountingDomainException("A contra voucher moves money between exactly two accounts.");

            var n = 0;
            foreach (var c in counters)
            {
                n++;
                if (c.AccountId <= 0) throw new AccountingDomainException($"Line {n}: choose an account.");
                if (c.Amount <= 0) throw new AccountingDomainException($"Line {n}: enter an amount greater than zero.");
                if (c.AccountId == cashAccountId)
                    throw new AccountingDomainException($"Line {n}: the account must differ from the cash/bank account.");
            }

            var total = counters.Sum(c => c.Amount);
            var cashIsDebit = type == VoucherType.Receipt;
            var lines = new List<VoucherLineInput>
            {
                cashIsDebit ? new VoucherLineInput(cashAccountId, total, 0) : new VoucherLineInput(cashAccountId, 0, total)
            };
            foreach (var c in counters)
                lines.Add(cashIsDebit
                    ? new VoucherLineInput(c.AccountId, 0, c.Amount, c.Narration, c.CostCenter)
                    : new VoucherLineInput(c.AccountId, c.Amount, 0, c.Narration, c.CostCenter));
            return lines;
        }

        /// <summary>Account-flag guards. <paramref name="cash"/> and <paramref name="counters"/> are the loaded accounts.</summary>
        public static void ValidateAccounts(VoucherType type, Account cash, IReadOnlyList<Account> counters)
        {
            if (!IsCashOrBank(cash))
                throw new AccountingDomainException($"'{cash.Code} {cash.Name}' is not a cash or bank account, so it cannot be used on this voucher.");
            var n = 0;
            foreach (var a in counters)
            {
                n++;
                if (type == VoucherType.Contra)
                {
                    if (!IsCashOrBank(a))
                        throw new AccountingDomainException($"Line {n}: a contra voucher only accepts cash or bank accounts; '{a.Code} {a.Name}' is not one.");
                }
                else if (IsCashOrBank(a))
                {
                    throw new AccountingDomainException(
                        $"Line {n}: '{a.Code} {a.Name}' is a cash/bank account. Use a contra voucher to move money between cash and bank accounts.");
                }
            }
        }

        /// <summary>Reverse of <see cref="Build"/>: recovers the cash/bank account and counter lines from stored lines, or null if the shape does not fit.</summary>
        public static (int CashAccountId, List<CounterLine> Counters)? Split(VoucherType type, IEnumerable<VoucherLineInput> lines)
        {
            if (!IsCashVoucher(type)) return null;
            var list = lines.ToList();
            var cashIsDebit = type == VoucherType.Receipt;
            var cashLines = list.Where(l => cashIsDebit ? l.Debit > 0 : l.Credit > 0).ToList();
            if (cashLines.Count != 1) return null;
            var counters = list.Where(l => !ReferenceEquals(l, cashLines[0]))
                .Select(l => new CounterLine(l.AccountId, cashIsDebit ? l.Credit : l.Debit, l.Narration, l.CostCenter)).ToList();
            return (cashLines[0].AccountId, counters);
        }

        public static (string Cash, string Counter) Label(VoucherType type) => type switch
        {
            VoucherType.Receipt => ("received into", "received from"),
            VoucherType.Payment => ("paid from", "paid to"),
            VoucherType.Contra => ("transfer from", "transfer to"),
            _ => ("cash/bank", "account")
        };

        private static bool IsCashOrBank(Account a) => a.IsCashAccount || a.IsBankAccount;
    }
}
