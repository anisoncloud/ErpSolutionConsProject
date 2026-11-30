using Erp.Core;
using Erp.Modules.Accounting.Enums;

namespace Erp.Modules.Accounting.Entities
{
    /// <summary>Bank details for a chart-of-accounts bank ledger.</summary>
    public class BankAccount : BaseEntity
    {
        public int? CompanyId { get; private set; }
        public int AccountId { get; private set; }
        public Account? Account { get; private set; }
        public string BankName { get; private set; } = string.Empty;
        public string? Branch { get; private set; }
        public string AccountNumber { get; private set; } = string.Empty;
        public string CurrencyCode { get; private set; } = "BDT";

        private BankAccount() { }

        public static BankAccount Create(int? companyId, Account ledger, string bankName, string? branch, string accountNumber,
            string currencyCode, string? by)
        {
            var b = new BankAccount { CompanyId = companyId, CreatedBy = by };
            b.Set(ledger, bankName, branch, accountNumber, currencyCode);
            return b;
        }

        public void Update(string bankName, string? branch, string accountNumber, string currencyCode, string? by)
        {
            Set(Account!, bankName, branch, accountNumber, currencyCode);
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }

        public void SetActive(bool active, string? by)
        {
            IsActive = active;
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }

        private void Set(Account ledger, string bankName, string? branch, string accountNumber, string currencyCode)
        {
            if (!ledger.IsBankAccount)
                throw new AccountingDomainException($"'{ledger.Code} {ledger.Name}' is not marked as a bank account in the chart of accounts.");
            if (string.IsNullOrWhiteSpace(bankName) || bankName.Trim().Length > 100) throw new AccountingDomainException("The bank name is required (up to 100 characters).");
            if (string.IsNullOrWhiteSpace(accountNumber) || accountNumber.Trim().Length > 40) throw new AccountingDomainException("The account number is required (up to 40 characters).");
            if (branch is { Length: > 100 }) throw new AccountingDomainException("The branch is limited to 100 characters.");
            if (string.IsNullOrWhiteSpace(currencyCode) || currencyCode.Trim().Length != 3) throw new AccountingDomainException("Use a 3-letter currency code.");
            AccountId = ledger.Id;
            Account = ledger;
            BankName = bankName.Trim();
            Branch = string.IsNullOrWhiteSpace(branch) ? null : branch.Trim();
            AccountNumber = accountNumber.Trim();
            CurrencyCode = currencyCode.Trim().ToUpperInvariant();
        }
    }

    /// <summary>One imported bank statement. Lines never change after import; they are only matched.</summary>
    public class BankStatement : BaseEntity
    {
        public int? CompanyId { get; private set; }
        public int BankAccountId { get; private set; }
        public BankAccount? BankAccount { get; private set; }
        public string? FileName { get; private set; }
        public DateTime FromDate { get; private set; }
        public DateTime ToDate { get; private set; }
        public decimal OpeningBalance { get; private set; }
        public decimal ClosingBalance { get; private set; }
        public List<BankStatementLine> Lines { get; private set; } = new();

        private BankStatement() { }

        public static BankStatement Create(int? companyId, int bankAccountId, string? fileName, decimal openingBalance, decimal closingBalance,
            IEnumerable<(DateTime Date, string? Description, string? Reference, decimal Amount)> lines, string? by)
        {
            var list = lines.ToList();
            if (list.Count == 0) throw new AccountingDomainException("The statement has no lines.");
            var s = new BankStatement
            {
                CompanyId = companyId, BankAccountId = bankAccountId, FileName = fileName, CreatedBy = by,
                OpeningBalance = openingBalance, ClosingBalance = closingBalance,
                FromDate = list.Min(l => l.Date).Date, ToDate = list.Max(l => l.Date).Date
            };
            // A statement that does not add up was mis-keyed or mis-parsed: refuse it rather than reconcile against wrong data.
            var sum = list.Sum(l => l.Amount);
            if (openingBalance + sum != closingBalance)
                throw new AccountingDomainException(
                    $"The statement does not add up: opening {openingBalance:N2} + lines {sum:N2} = {openingBalance + sum:N2}, but closing is {closingBalance:N2}.");
            var no = 1;
            foreach (var l in list.OrderBy(l => l.Date))
                s.Lines.Add(BankStatementLine.Create(bankAccountId, no++, l.Date, l.Description, l.Reference, l.Amount));
            return s;
        }
    }

    public class BankStatementLine : BaseEntity
    {
        public int StatementId { get; private set; }
        public BankStatement? Statement { get; private set; }
        public int BankAccountId { get; private set; }
        public int LineNo { get; private set; }
        public DateTime Date { get; private set; }
        public string? Description { get; private set; }
        /// <summary>Cheque number or bank reference.</summary>
        public string? Reference { get; private set; }
        /// <summary>Positive = money in (deposit), negative = money out (withdrawal, charge).</summary>
        public decimal Amount { get; private set; }
        /// <summary>The draft voucher created from this line to record something the books are missing (bank charge, interest).</summary>
        public int? AdjustmentVoucherId { get; private set; }

        private BankStatementLine() { }

        internal static BankStatementLine Create(int bankAccountId, int lineNo, DateTime date, string? description, string? reference, decimal amount)
        {
            if (amount == 0) throw new AccountingDomainException($"Line {lineNo}: the amount cannot be zero.");
            if (decimal.Round(amount, 4) != amount) throw new AccountingDomainException($"Line {lineNo}: at most 4 decimal places.");
            return new BankStatementLine
            {
                BankAccountId = bankAccountId, LineNo = lineNo, Date = date.Date,
                Description = Trim(description, 300), Reference = Trim(reference, 60), Amount = amount
            };
        }

        public void LinkAdjustment(int voucherId)
        {
            if (AdjustmentVoucherId != null) throw new AccountingDomainException("An adjustment voucher was already created for this line.");
            AdjustmentVoucherId = voucherId;
        }

        private static string? Trim(string? v, int max)
        {
            if (string.IsNullOrWhiteSpace(v)) return null;
            v = v.Trim();
            return v.Length > max ? v[..max] : v;
        }
    }

    /// <summary>
    /// Links a statement line to a ledger entry. Rows sharing a <see cref="GroupId"/> form one match, so one line can match
    /// several entries (merge) and one entry several lines (split), as long as the amounts net to the same figure.
    /// Exactly one of <see cref="StatementLineId"/> / <see cref="LedgerEntryId"/> is set on a row.
    /// </summary>
    public class BankMatch : BaseEntity
    {
        public int? CompanyId { get; private set; }
        public int BankAccountId { get; private set; }
        public Guid GroupId { get; private set; }
        public int? StatementLineId { get; private set; }
        public int? LedgerEntryId { get; private set; }
        public bool IsAuto { get; private set; }
        /// <summary>Set when the match is part of a completed reconciliation; it can then no longer be undone.</summary>
        public int? ReconciliationId { get; private set; }

        private BankMatch() { }

        public static BankMatch ForLine(int? companyId, int bankAccountId, Guid group, int lineId, bool auto, string? by) =>
            new() { CompanyId = companyId, BankAccountId = bankAccountId, GroupId = group, StatementLineId = lineId, IsAuto = auto, CreatedBy = by };

        public static BankMatch ForEntry(int? companyId, int bankAccountId, Guid group, int entryId, bool auto, string? by) =>
            new() { CompanyId = companyId, BankAccountId = bankAccountId, GroupId = group, LedgerEntryId = entryId, IsAuto = auto, CreatedBy = by };

        public void Lock(int reconciliationId) => ReconciliationId = reconciliationId;
    }

    /// <summary>A cheque issued (payment) or received (deposit) and where it stands.</summary>
    public class Cheque : BaseEntity
    {
        public int? CompanyId { get; private set; }
        public int BankAccountId { get; private set; }
        public BankAccount? BankAccount { get; private set; }
        public ChequeDirection Direction { get; private set; }
        public string ChequeNo { get; private set; } = string.Empty;
        public DateTime ChequeDate { get; private set; }
        public decimal Amount { get; private set; }
        public string? Party { get; private set; }
        public int? VoucherId { get; private set; }
        public ChequeStatus Status { get; private set; } = ChequeStatus.Issued;
        public DateTime? StatusDate { get; private set; }
        public string? Notes { get; private set; }

        private Cheque() { }

        public static Cheque Create(int? companyId, int bankAccountId, ChequeDirection direction, string chequeNo, DateTime chequeDate,
            decimal amount, string? party, int? voucherId, string? notes, string? by)
        {
            if (string.IsNullOrWhiteSpace(chequeNo) || chequeNo.Trim().Length > 30) throw new AccountingDomainException("The cheque number is required (up to 30 characters).");
            if (amount <= 0) throw new AccountingDomainException("The cheque amount must be greater than zero.");
            if (decimal.Round(amount, 4) != amount) throw new AccountingDomainException("At most 4 decimal places.");
            if (party is { Length: > 150 }) throw new AccountingDomainException("The party is limited to 150 characters.");
            if (notes is { Length: > 300 }) throw new AccountingDomainException("Notes are limited to 300 characters.");
            return new Cheque
            {
                CompanyId = companyId, BankAccountId = bankAccountId, Direction = direction, ChequeNo = chequeNo.Trim(), ChequeDate = chequeDate.Date,
                Amount = amount, Party = string.IsNullOrWhiteSpace(party) ? null : party.Trim(), VoucherId = voucherId,
                Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(), CreatedBy = by
            };
        }

        /// <summary>A cheque dated in the future that has not cleared yet.</summary>
        public bool IsPostDated(DateTime today) => Status == ChequeStatus.Issued && ChequeDate > today.Date;

        public void Clear(DateTime date, string? by) => Move(ChequeStatus.Cleared, date, by, null);

        public void Bounce(DateTime date, string? reason, string? by)
        {
            if (string.IsNullOrWhiteSpace(reason)) throw new AccountingDomainException("Give the reason the cheque bounced.");
            Move(ChequeStatus.Bounced, date, by, reason);
        }

        public void Cancel(DateTime date, string? by) => Move(ChequeStatus.Cancelled, date, by, null);

        private void Move(ChequeStatus to, DateTime date, string? by, string? note)
        {
            // Issued -> Cleared | Bounced | Cancelled. A bounced cheque can still be cancelled, nothing else is reversible.
            var ok = Status == ChequeStatus.Issued || (Status == ChequeStatus.Bounced && to == ChequeStatus.Cancelled);
            if (!ok) throw new AccountingDomainException($"A {Status} cheque cannot become {to}.");
            Status = to;
            StatusDate = date.Date;
            if (note != null) Notes = string.IsNullOrWhiteSpace(Notes) ? note.Trim() : $"{Notes} | {note.Trim()}";
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }
    }

    /// <summary>The signed-off result of reconciling one statement. Once complete, its matches are locked.</summary>
    public class BankReconciliation : BaseEntity
    {
        public int? CompanyId { get; private set; }
        public int BankAccountId { get; private set; }
        public int StatementId { get; private set; }
        public DateTime AsOfDate { get; private set; }
        public decimal StatementBalance { get; private set; }
        public decimal GlBalance { get; private set; }
        public decimal DepositsInTransit { get; private set; }
        public decimal OutstandingPayments { get; private set; }
        public decimal UnrecordedDeposits { get; private set; }
        public decimal UnrecordedWithdrawals { get; private set; }
        public string? CompletedBy { get; private set; }
        public DateTime CompletedAt { get; private set; }

        private BankReconciliation() { }

        public static BankReconciliation Complete(int? companyId, int bankAccountId, int statementId, DateTime asOf,
            ReconciliationFigures f, string? by)
        {
            if (f.Difference != 0)
                throw new AccountingDomainException($"The reconciliation is out by {f.Difference:N2}; it can only be completed at zero.");
            return new BankReconciliation
            {
                CompanyId = companyId, BankAccountId = bankAccountId, StatementId = statementId, AsOfDate = asOf.Date,
                StatementBalance = f.StatementBalance, GlBalance = f.GlBalance, DepositsInTransit = f.DepositsInTransit,
                OutstandingPayments = f.OutstandingPayments, UnrecordedDeposits = f.UnrecordedDeposits,
                UnrecordedWithdrawals = f.UnrecordedWithdrawals, CompletedBy = by, CompletedAt = DateTime.UtcNow, CreatedBy = by
            };
        }
    }

    /// <summary>The numbers of a bank reconciliation statement.</summary>
    public record ReconciliationFigures(decimal StatementBalance, decimal GlBalance, decimal DepositsInTransit, decimal OutstandingPayments,
        decimal UnrecordedDeposits, decimal UnrecordedWithdrawals)
    {
        /// <summary>Statement balance + deposits in transit - outstanding payments.</summary>
        public decimal AdjustedBankBalance => StatementBalance + DepositsInTransit - OutstandingPayments;
        /// <summary>GL balance + deposits and interest the bank has but the books lack - charges the bank took that the books lack.</summary>
        public decimal AdjustedBookBalance => GlBalance + UnrecordedDeposits - UnrecordedWithdrawals;
        public decimal Difference => AdjustedBankBalance - AdjustedBookBalance;
    }
}
