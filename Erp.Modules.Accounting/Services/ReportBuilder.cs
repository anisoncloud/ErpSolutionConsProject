using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;

namespace Erp.Modules.Accounting.Services
{
    /// <summary>
    /// Pure report arithmetic over per-account ledger totals (no database access, so it is unit tested directly).
    /// An account's stored opening balance counts as a balance at the start of its opening date: it is treated as a
    /// ledger line on the day before, so a report that starts on the opening date shows it as opening.
    /// </summary>
    public static class ReportBuilder
    {
        /// <summary>Adds each account's stored opening balance to the totals (creating rows as needed) and returns the merged list.</summary>
        public static List<AccountTotals> ApplyOpeningBalances(IEnumerable<Account> accounts, IEnumerable<AccountTotals> totals, DateTime from, DateTime to)
        {
            var byId = totals.ToDictionary(t => t.AccountId);
            foreach (var a in accounts.Where(a => !a.IsGroup && a.OpeningBalance != 0))
            {
                var (date, debit, credit) = OpeningLine(a);
                if (!byId.TryGetValue(a.Id, out var t)) byId[a.Id] = t = new AccountTotals { AccountId = a.Id };
                if (date < from) { t.OpenDebit += debit; t.OpenCredit += credit; }
                else if (date <= to) { t.PeriodDebit += debit; t.PeriodCredit += credit; }
            }
            return byId.Values.ToList();
        }

        /// <summary>The opening balance as a synthetic ledger line (date, debit, credit).</summary>
        public static (DateTime Date, decimal Debit, decimal Credit) OpeningLine(Account a)
        {
            var date = a.OpeningBalanceDate?.Date.AddDays(-1) ?? DateTime.MinValue;
            // The stored amount is in the account's normal direction; a negative amount means the opposite side.
            var signedDebit = a.NormalBalance == NormalBalance.Debit ? a.OpeningBalance : -a.OpeningBalance;
            return signedDebit >= 0 ? (date, signedDebit, 0m) : (date, 0m, -signedDebit);
        }

        public static TrialBalanceDto TrialBalance(IReadOnlyCollection<Account> accounts, IEnumerable<AccountTotals> totals,
            DateTime from, DateTime to, bool hideZero)
        {
            var byId = accounts.ToDictionary(a => a.Id);
            var dto = new TrialBalanceDto { From = from, To = to, HideZero = hideZero };
            foreach (var t in totals)
            {
                if (!byId.TryGetValue(t.AccountId, out var a) || a.IsGroup) continue;
                var open = t.OpenDebit - t.OpenCredit;
                var close = open + t.PeriodDebit - t.PeriodCredit;
                var row = new TrialBalanceRow
                {
                    AccountId = a.Id, Code = a.Code, Name = a.Name, Section = SectionOf(a, byId),
                    OpeningDebit = Math.Max(open, 0), OpeningCredit = Math.Max(-open, 0),
                    PeriodDebit = t.PeriodDebit, PeriodCredit = t.PeriodCredit,
                    ClosingDebit = Math.Max(close, 0), ClosingCredit = Math.Max(-close, 0)
                };
                var isZero = open == 0 && t.PeriodDebit == 0 && t.PeriodCredit == 0;
                if (!(hideZero && isZero)) dto.Rows.Add(row);
            }
            if (!hideZero)
                foreach (var a in accounts.Where(a => !a.IsGroup && a.IsActive && dto.Rows.All(r => r.AccountId != a.Id)))
                    dto.Rows.Add(new TrialBalanceRow { AccountId = a.Id, Code = a.Code, Name = a.Name, Section = SectionOf(a, byId) });
            dto.Rows = dto.Rows.OrderBy(r => r.Code, StringComparer.Ordinal).ToList();
            return dto;
        }

        /// <summary>Income and expense for the range only (movement, not balances carried in).</summary>
        public static IncomeStatementDto IncomeStatement(IReadOnlyCollection<Account> accounts, IEnumerable<AccountTotals> totals, DateTime from, DateTime to)
        {
            var byId = accounts.ToDictionary(a => a.Id);
            var dto = new IncomeStatementDto { From = from, To = to };
            foreach (var t in totals)
            {
                if (!byId.TryGetValue(t.AccountId, out var a) || a.IsGroup) continue;
                if (a.AccountType == AccountType.Income)
                    AddLine(dto.Income, a, byId, t.PeriodCredit - t.PeriodDebit);
                else if (a.AccountType == AccountType.Expense)
                    AddLine(dto.Expenses, a, byId, t.PeriodDebit - t.PeriodCredit);
            }
            dto.Income = Sort(dto.Income);
            dto.Expenses = Sort(dto.Expenses);
            return dto;
        }

        /// <summary>Balances up to <paramref name="asOf"/>. <paramref name="totals"/> must have been built with From = DateTime.MinValue.</summary>
        public static BalanceSheetDto BalanceSheet(IReadOnlyCollection<Account> accounts, IEnumerable<AccountTotals> totals, DateTime asOf)
        {
            var byId = accounts.ToDictionary(a => a.Id);
            var dto = new BalanceSheetDto { AsOf = asOf };
            decimal income = 0, expense = 0;
            foreach (var t in totals)
            {
                if (!byId.TryGetValue(t.AccountId, out var a) || a.IsGroup) continue;
                var net = t.OpenDebit + t.PeriodDebit - t.OpenCredit - t.PeriodCredit; // debit positive
                switch (a.AccountType)
                {
                    case AccountType.Asset: AddLine(dto.Assets, a, byId, net); break;
                    case AccountType.Liability: AddLine(dto.Liabilities, a, byId, -net); break;
                    case AccountType.Equity: AddLine(dto.Equity, a, byId, -net); break;
                    case AccountType.Income: income += -net; break;
                    case AccountType.Expense: expense += net; break;
                }
            }
            dto.Assets = Sort(dto.Assets);
            dto.Liabilities = Sort(dto.Liabilities);
            dto.Equity = Sort(dto.Equity);
            dto.CurrentEarnings = income - expense;
            return dto;
        }

        /// <summary>General ledger rows with a running balance (debit positive). Opening balance given by the caller.</summary>
        public static GeneralLedgerDto GeneralLedger(Account account, decimal opening, IEnumerable<LedgerEntryDto> entries,
            DateTime from, DateTime to, bool truncated)
        {
            var dto = new GeneralLedgerDto
            {
                AccountId = account.Id, AccountCode = account.Code, AccountName = account.Name,
                From = from, To = to, OpeningBalance = opening, Truncated = truncated
            };
            var running = opening;
            var rows = entries.Select(e => new GeneralLedgerRow
            {
                Date = e.Date, VoucherId = e.VoucherId, VoucherNo = e.VoucherNo, Narration = e.Narration, Debit = e.Debit, Credit = e.Credit
            }).ToList();

            // An opening balance dated inside the range appears as its own first row.
            var (obDate, obDr, obCr) = OpeningLine(account);
            if (account.OpeningBalance != 0 && obDate >= from && obDate <= to)
                rows.Add(new GeneralLedgerRow { Date = obDate.AddDays(1), VoucherNo = "Opening", Narration = "Opening balance", Debit = obDr, Credit = obCr });

            foreach (var r in rows.OrderBy(r => r.Date).ThenBy(r => r.VoucherNo == "Opening" ? 0 : 1)) // stable: same-day entries keep posting order
            {
                running += r.Debit - r.Credit;
                r.Balance = running;
                dto.Rows.Add(r);
            }
            return dto;
        }

        /// <summary>Heading to group a line under: the level-2 ancestor for deep accounts, the root for shallow ones.</summary>
        public static string SectionOf(Account a, IReadOnlyDictionary<int, Account> byId)
        {
            if (a.Level <= 1) return a.Name;
            if (a.Level == 2) return ParentName(a, byId);
            var cur = a;
            while (cur.Level > 2 && cur.ParentId is int p && byId.TryGetValue(p, out var parent)) cur = parent;
            return cur.Name;
        }

        private static string ParentName(Account a, IReadOnlyDictionary<int, Account> byId) =>
            a.ParentId is int p && byId.TryGetValue(p, out var parent) ? parent.Name : a.Name;

        private static void AddLine(List<StatementLine> list, Account a, IReadOnlyDictionary<int, Account> byId, decimal amount)
        {
            if (amount == 0) return;
            list.Add(new StatementLine { AccountId = a.Id, Code = a.Code, Name = a.Name, Section = SectionOf(a, byId), Amount = amount });
        }

        private static List<StatementLine> Sort(List<StatementLine> lines) => lines.OrderBy(l => l.Code, StringComparer.Ordinal).ToList();
    }
}
