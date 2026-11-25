using System.Text.RegularExpressions;
using Erp.Core;
using Erp.Modules.Accounting.Enums;

namespace Erp.Modules.Accounting.Entities
{
    /// <summary>
    /// Chart-of-accounts node. All structural rules live here so no caller can bypass them:
    /// group accounts never take postings, type is inherited from the root, postings freeze the code.
    /// </summary>
    public class Account : BaseEntity
    {
        public const int DefaultMaxDepth = 6;
        private static readonly Regex CodePattern = new(@"^[0-9A-Za-z]+(-[0-9A-Za-z]+)*$", RegexOptions.Compiled);

        public int? CompanyId { get; private set; }
        public string Code { get; private set; } = string.Empty;
        public string Name { get; private set; } = string.Empty;
        public string? NameBn { get; private set; }
        public int? ParentId { get; private set; }
        public Account? Parent { get; private set; }
        public ICollection<Account> Children { get; private set; } = new List<Account>();
        public int Level { get; private set; } = 1;
        public AccountType AccountType { get; private set; }
        public NormalBalance NormalBalance { get; private set; }
        public bool IsGroup { get; private set; }
        public bool IsPostingAllowed { get; private set; }
        public bool IsBankAccount { get; private set; }
        public bool IsCashAccount { get; private set; }
        public bool IsControlAccount { get; private set; }
        /// <summary>Seeded root pillars. Cannot be deleted, deactivated, moved or re-typed.</summary>
        public bool IsSystem { get; private set; }
        /// <summary>Set by the posting engine on first posting. Freezes code, currency and group/leaf status.</summary>
        public bool HasPostings { get; private set; }
        public string CurrencyCode { get; private set; } = "BDT";
        public decimal OpeningBalance { get; private set; }
        public DateTime? OpeningBalanceDate { get; private set; }
        public int? TaxCodeId { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

        private Account() { }

        public static NormalBalance NormalBalanceFor(AccountType type) =>
            type is AccountType.Asset or AccountType.Expense ? NormalBalance.Debit : NormalBalance.Credit;

        public static Account CreateRoot(int? companyId, string code, string name, AccountType type, string? nameBn = null)
        {
            ValidateCode(code);
            ValidateName(name);
            return new Account
            {
                CompanyId = companyId, Code = code.Trim(), Name = name.Trim(), NameBn = nameBn?.Trim(),
                AccountType = type, NormalBalance = NormalBalanceFor(type),
                IsGroup = true, IsPostingAllowed = false, IsSystem = true, Level = 1
            };
        }

        public static Account CreateChild(Account parent, string code, string name, bool isGroup,
            string? nameBn = null, int maxDepth = DefaultMaxDepth)
        {
            ArgumentNullException.ThrowIfNull(parent);
            ValidateCode(code);
            ValidateName(name);
            EnsureCanHaveChildren(parent);
            if (parent.Level + 1 > maxDepth)
                throw new AccountingDomainException($"Maximum account depth of {maxDepth} levels would be exceeded.");

            return new Account
            {
                CompanyId = parent.CompanyId, Code = code.Trim(), Name = name.Trim(), NameBn = nameBn?.Trim(),
                ParentId = parent.Id == 0 ? null : parent.Id, Parent = parent,
                Level = parent.Level + 1, AccountType = parent.AccountType, NormalBalance = parent.NormalBalance,
                IsGroup = isGroup, IsPostingAllowed = !isGroup, CurrencyCode = parent.CurrencyCode
            };
        }

        public void UpdateDetails(string code, string name, string? nameBn, string currencyCode)
        {
            ValidateName(name);
            ValidateCode(code);
            if (string.IsNullOrWhiteSpace(currencyCode) || currencyCode.Trim().Length != 3)
                throw new AccountingDomainException("Currency code must be a 3-letter ISO code.");
            if (HasPostings && !string.Equals(Code, code.Trim(), StringComparison.Ordinal))
                throw new AccountingDomainException("The account code cannot be changed after the account has postings.");
            if (HasPostings && !string.Equals(CurrencyCode, currencyCode.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new AccountingDomainException("The currency cannot be changed after the account has postings.");

            Code = code.Trim();
            Name = name.Trim();
            NameBn = string.IsNullOrWhiteSpace(nameBn) ? null : nameBn.Trim();
            CurrencyCode = currencyCode.Trim().ToUpperInvariant();
        }

        public void SetFlags(bool isBank, bool isCash, bool isControl, int? taxCodeId)
        {
            if ((isBank || isCash || isControl) && IsGroup)
                throw new AccountingDomainException("Bank, cash and control flags apply to posting accounts only.");
            if (isBank && isCash)
                throw new AccountingDomainException("An account cannot be both a bank and a cash account.");
            if ((isBank || isCash) && AccountType != AccountType.Asset)
                throw new AccountingDomainException("Only asset accounts can be bank or cash accounts.");

            IsBankAccount = isBank;
            IsCashAccount = isCash;
            IsControlAccount = isControl;
            TaxCodeId = taxCodeId;
        }

        public void SetOpeningBalance(decimal amount, DateTime? asOf)
        {
            if (IsGroup && amount != 0)
                throw new AccountingDomainException("Group accounts cannot hold an opening balance; they only roll up.");
            if (HasPostings && (amount != OpeningBalance || asOf?.Date != OpeningBalanceDate))
                throw new AccountingDomainException("The opening balance cannot be changed after the account has postings.");
            if (amount < 0)
                throw new AccountingDomainException("Enter the opening balance as a positive amount on the account's normal balance side.");
            if (amount != 0 && asOf is null)
                throw new AccountingDomainException("An opening balance needs an as-of date.");

            OpeningBalance = decimal.Round(amount, 4);
            OpeningBalanceDate = amount == 0 ? null : asOf!.Value.Date;
        }

        /// <summary>Changes group/leaf status. A group must have no postings; a leaf must have no children.</summary>
        public void ChangeGroupFlag(bool isGroup, bool hasChildren)
        {
            if (IsSystem) throw new AccountingDomainException("Root accounts are always groups.");
            if (isGroup == IsGroup) return;

            if (isGroup)
            {
                if (HasPostings) throw new AccountingDomainException("An account with postings cannot be converted into a group.");
                if (OpeningBalance != 0) throw new AccountingDomainException("Clear the opening balance before converting to a group.");
                IsGroup = true;
                IsPostingAllowed = false;
                IsBankAccount = IsCashAccount = IsControlAccount = false;
            }
            else
            {
                if (hasChildren) throw new AccountingDomainException("A group with child accounts cannot become a posting account.");
                IsGroup = false;
                IsPostingAllowed = true;
            }
        }

        public void MoveTo(Account newParent, bool newParentIsInsideThisSubtree, int subtreeDepth, int maxDepth = DefaultMaxDepth)
        {
            ArgumentNullException.ThrowIfNull(newParent);
            if (IsSystem) throw new AccountingDomainException("Root accounts cannot be moved.");
            if (ReferenceEquals(newParent, this) || newParentIsInsideThisSubtree)
                throw new AccountingDomainException("An account cannot be moved under itself or its own descendants.");
            if (newParent.AccountType != AccountType)
                throw new AccountingDomainException("An account can only move within the same account type.");
            EnsureCanHaveChildren(newParent);
            if (newParent.Level + subtreeDepth > maxDepth)
                throw new AccountingDomainException($"Moving here would exceed the maximum depth of {maxDepth} levels.");

            Parent = newParent;
            ParentId = newParent.Id;
            Level = newParent.Level + 1;
        }

        /// <summary>Used when an ancestor moved: re-levels this node.</summary>
        public void SetLevel(int level) => Level = level;

        public void MarkHasPostings() => HasPostings = true;

        public void Deactivate(bool hasActiveChildren)
        {
            if (IsSystem) throw new AccountingDomainException("Root accounts cannot be deactivated.");
            if (hasActiveChildren) throw new AccountingDomainException("Deactivate or move the active child accounts first.");
            IsActive = false;
        }

        public void Activate(bool parentIsActive)
        {
            if (!parentIsActive) throw new AccountingDomainException("Activate the parent account first.");
            IsActive = true;
        }

        public void EnsureCanDelete(bool hasChildren)
        {
            if (IsSystem) throw new AccountingDomainException("Root accounts cannot be deleted.");
            if (HasPostings) throw new AccountingDomainException("An account with postings cannot be deleted. Deactivate it instead.");
            if (hasChildren) throw new AccountingDomainException("An account with child accounts cannot be deleted. Deactivate it instead.");
        }

        /// <summary>True when this account may receive a posting line.</summary>
        public bool CanReceivePostings => IsActive && !IsDeleted && !IsGroup && IsPostingAllowed;

        private static void EnsureCanHaveChildren(Account parent)
        {
            if (!parent.IsGroup)
                throw new AccountingDomainException($"'{parent.Code} {parent.Name}' is a posting account and cannot have child accounts.");
            if (!parent.IsActive)
                throw new AccountingDomainException($"'{parent.Code} {parent.Name}' is inactive.");
        }

        private static void ValidateCode(string code)
        {
            if (string.IsNullOrWhiteSpace(code) || code.Trim().Length > 30 || !CodePattern.IsMatch(code.Trim()))
                throw new AccountingDomainException("Account code must be letters/digits separated by '-' (e.g. 1-1-1-003), up to 30 characters.");
        }

        private static void ValidateName(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 200)
                throw new AccountingDomainException("Account name is required (up to 200 characters).");
        }
    }
}
