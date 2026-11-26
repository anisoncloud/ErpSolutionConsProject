namespace Erp.Modules.Accounting.DTOs
{
    /// <summary>Per-account sums read from the ledger: before <c>From</c> (opening) and within the range (period).</summary>
    public class AccountTotals
    {
        public int AccountId { get; set; }
        public decimal OpenDebit { get; set; }
        public decimal OpenCredit { get; set; }
        public decimal PeriodDebit { get; set; }
        public decimal PeriodCredit { get; set; }
    }

    public class LedgerEntryDto
    {
        public DateTime Date { get; set; }
        public int VoucherId { get; set; }
        public string VoucherNo { get; set; } = string.Empty;
        public string? Narration { get; set; }
        public int AccountId { get; set; }
        public string AccountCode { get; set; } = string.Empty;
        public string AccountName { get; set; } = string.Empty;
        public decimal Debit { get; set; }
        public decimal Credit { get; set; }
    }

    public class DateRangeDto
    {
        public DateTime From { get; set; }
        public DateTime To { get; set; }
    }

    // ---- Trial balance ----
    public class TrialBalanceRow
    {
        public int AccountId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Section { get; set; } = string.Empty;
        public decimal OpeningDebit { get; set; }
        public decimal OpeningCredit { get; set; }
        public decimal PeriodDebit { get; set; }
        public decimal PeriodCredit { get; set; }
        public decimal ClosingDebit { get; set; }
        public decimal ClosingCredit { get; set; }
    }

    public class TrialBalanceDto
    {
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public bool HideZero { get; set; } = true;
        public List<TrialBalanceRow> Rows { get; set; } = new();
        public decimal OpeningDebit => Rows.Sum(r => r.OpeningDebit);
        public decimal OpeningCredit => Rows.Sum(r => r.OpeningCredit);
        public decimal PeriodDebit => Rows.Sum(r => r.PeriodDebit);
        public decimal PeriodCredit => Rows.Sum(r => r.PeriodCredit);
        public decimal ClosingDebit => Rows.Sum(r => r.ClosingDebit);
        public decimal ClosingCredit => Rows.Sum(r => r.ClosingCredit);
        /// <summary>Opening, period and closing debits must each equal the matching credits.</summary>
        public bool IsBalanced => OpeningDebit == OpeningCredit && PeriodDebit == PeriodCredit && ClosingDebit == ClosingCredit;
    }

    // ---- General ledger / cash book ----
    public class GeneralLedgerRow
    {
        public DateTime Date { get; set; }
        public int? VoucherId { get; set; }
        public string VoucherNo { get; set; } = string.Empty;
        public string? Narration { get; set; }
        public decimal Debit { get; set; }
        public decimal Credit { get; set; }
        /// <summary>Running balance, debit positive.</summary>
        public decimal Balance { get; set; }
    }

    public class GeneralLedgerDto
    {
        public int AccountId { get; set; }
        public string AccountCode { get; set; } = string.Empty;
        public string AccountName { get; set; } = string.Empty;
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        /// <summary>Debit positive, credit negative.</summary>
        public decimal OpeningBalance { get; set; }
        public List<GeneralLedgerRow> Rows { get; set; } = new();
        public decimal TotalDebit => Rows.Sum(r => r.Debit);
        public decimal TotalCredit => Rows.Sum(r => r.Credit);
        public decimal ClosingBalance => OpeningBalance + TotalDebit - TotalCredit;
        public bool Truncated { get; set; }
    }

    public class CashBankBalanceDto
    {
        public int AccountId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public bool IsBank { get; set; }
        /// <summary>Debit positive, credit negative.</summary>
        public decimal Balance { get; set; }
    }

    // ---- Income statement and balance sheet ----
    public class StatementLine
    {
        public int AccountId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Section { get; set; } = string.Empty;
        public decimal Amount { get; set; }
    }

    public class IncomeStatementDto
    {
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public List<StatementLine> Income { get; set; } = new();
        public List<StatementLine> Expenses { get; set; } = new();
        public decimal TotalIncome => Income.Sum(l => l.Amount);
        public decimal TotalExpenses => Expenses.Sum(l => l.Amount);
        public decimal NetProfit => TotalIncome - TotalExpenses;
    }

    public class BalanceSheetDto
    {
        public DateTime AsOf { get; set; }
        public List<StatementLine> Assets { get; set; } = new();
        public List<StatementLine> Liabilities { get; set; } = new();
        public List<StatementLine> Equity { get; set; } = new();
        /// <summary>Income minus expenses to date. Shown separately until year-end closing moves it into equity.</summary>
        public decimal CurrentEarnings { get; set; }
        public decimal TotalAssets => Assets.Sum(l => l.Amount);
        public decimal TotalLiabilities => Liabilities.Sum(l => l.Amount);
        public decimal TotalEquity => Equity.Sum(l => l.Amount) + CurrentEarnings;
        public decimal Difference => TotalAssets - TotalLiabilities - TotalEquity;
        public bool IsBalanced => Difference == 0;
    }

    public class DayBookDto
    {
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public List<LedgerEntryDto> Entries { get; set; } = new();
        public bool Truncated { get; set; }
        public decimal TotalDebit => Entries.Sum(e => e.Debit);
        public decimal TotalCredit => Entries.Sum(e => e.Credit);
    }
}
