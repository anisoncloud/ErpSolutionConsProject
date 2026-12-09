using Erp.Core;
using Erp.Modules.Accounting.Enums;

namespace Erp.Modules.Accounting.Entities
{
    /// <summary>
    /// One party document waiting to be settled. A charge (customer invoice, supplier bill) is what the party owes or is owed;
    /// a credit (receipt, payment, credit/debit note, advance) reduces charges. Allocations match credits to charges.
    /// An unallocated credit is the party's advance. Amounts are always positive; <see cref="IsCharge"/> gives the direction.
    /// </summary>
    public class OpenItem : BaseEntity
    {
        public int? CompanyId { get; private set; }
        public int PartyId { get; private set; }
        public Party? Party { get; private set; }
        public int VoucherId { get; private set; }
        public string VoucherNo { get; private set; } = string.Empty;
        public VoucherType VoucherType { get; private set; }
        public DateTime DocumentDate { get; private set; }
        public DateTime DueDate { get; private set; }
        public bool IsCharge { get; private set; }
        public decimal OriginalAmount { get; private set; }
        public decimal AllocatedAmount { get; private set; }
        public int ControlAccountId { get; private set; }
        public string? Narration { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

        private OpenItem() { }

        public decimal OutstandingAmount => OriginalAmount - AllocatedAmount;

        public static OpenItem Create(Voucher voucher, Party party, VoucherLine partyLine, bool isCharge, DateTime dueDate, string? by)
        {
            var amount = partyLine.Debit > 0 ? partyLine.Debit : partyLine.Credit;
            if (amount <= 0) throw new AccountingDomainException("A party line needs an amount.");
            return new OpenItem
            {
                CompanyId = voucher.CompanyId, PartyId = party.Id, VoucherId = voucher.Id,
                VoucherNo = voucher.VoucherNo ?? throw new AccountingDomainException("The voucher has no number."),
                VoucherType = voucher.VoucherType, DocumentDate = voucher.VoucherDate, DueDate = dueDate.Date,
                IsCharge = isCharge, OriginalAmount = amount, ControlAccountId = partyLine.AccountId,
                Narration = voucher.Narration, CreatedBy = by
            };
        }

        public ItemStatus StatusAt(DateTime asOf)
        {
            if (OutstandingAmount <= 0) return ItemStatus.Paid;
            if (IsCharge && DueDate < asOf.Date) return ItemStatus.Overdue;
            return AllocatedAmount > 0 ? ItemStatus.PartiallyPaid : ItemStatus.Open;
        }

        public void Allocate(decimal amount)
        {
            if (amount <= 0) throw new AccountingDomainException("The allocated amount must be greater than zero.");
            if (amount > OutstandingAmount)
                throw new AccountingDomainException($"{VoucherNo}: only {OutstandingAmount:N2} is outstanding, cannot allocate {amount:N2}.");
            AllocatedAmount += amount;
        }

        public void Release(decimal amount)
        {
            if (amount <= 0 || amount > AllocatedAmount)
                throw new AccountingDomainException($"{VoucherNo}: cannot release {amount:N2} of {AllocatedAmount:N2} allocated.");
            AllocatedAmount -= amount;
        }
    }

    /// <summary>
    /// Matches part of a credit item to a charge item. While the voucher is still a draft it is only an intention
    /// (<see cref="CreditItemId"/> is null, <see cref="IsApplied"/> false) and changes no balance; posting applies it.
    /// </summary>
    public class Allocation : BaseEntity
    {
        public int? CompanyId { get; private set; }
        /// <summary>The receipt/payment voucher that created it; null for a manual match.</summary>
        public int? VoucherId { get; private set; }
        public int ChargeItemId { get; private set; }
        public OpenItem? ChargeItem { get; private set; }
        public int? CreditItemId { get; private set; }
        public OpenItem? CreditItem { get; private set; }
        public decimal Amount { get; private set; }
        public bool IsApplied { get; private set; }
        public DateTime? AppliedOn { get; private set; }
        /// <summary>Set when another module asked for the match; (SourceModule, SourceKey) is unique so asking twice matches once.</summary>
        public string? SourceModule { get; private set; }
        public string? SourceKey { get; private set; }

        private Allocation() { }

        public void SetSource(string module, string key)
        {
            if (string.IsNullOrWhiteSpace(module) || module.Trim().Length > 50) throw new AccountingDomainException("The source module is required (up to 50 characters).");
            if (string.IsNullOrWhiteSpace(key) || key.Trim().Length > 100) throw new AccountingDomainException("The source key is required (up to 100 characters).");
            if (SourceModule != null) throw new AccountingDomainException("The source of a match cannot be changed.");
            SourceModule = module.Trim();
            SourceKey = key.Trim();
        }

        public static Allocation Intend(int? companyId, int voucherId, int chargeItemId, decimal amount, string? by)
        {
            if (amount <= 0) throw new AccountingDomainException("The allocated amount must be greater than zero.");
            return new Allocation { CompanyId = companyId, VoucherId = voucherId, ChargeItemId = chargeItemId, Amount = amount, CreatedBy = by };
        }

        public static Allocation Manual(int? companyId, OpenItem credit, OpenItem charge, decimal amount, DateTime on, string? by)
        {
            var a = new Allocation { CompanyId = companyId, ChargeItemId = charge.Id, Amount = amount, CreatedBy = by };
            a.Apply(credit, charge, on);
            return a;
        }

        /// <summary>Moves the amount onto both items. Fails if either has less outstanding than the amount.</summary>
        public void Apply(OpenItem credit, OpenItem charge, DateTime on)
        {
            if (IsApplied) throw new AccountingDomainException("The allocation is already applied.");
            if (credit.IsCharge || !charge.IsCharge)
                throw new AccountingDomainException("An allocation matches a credit to a charge.");
            if (credit.PartyId != charge.PartyId)
                throw new AccountingDomainException("A credit can only be allocated to a document of the same party.");
            charge.Allocate(Amount);
            credit.Allocate(Amount);
            ChargeItemId = charge.Id;
            CreditItemId = credit.Id;
            IsApplied = true;
            AppliedOn = on.Date;
        }

        /// <summary>Undoes an applied allocation (the row is then soft-deleted by the caller).</summary>
        public void Unapply(OpenItem credit, OpenItem charge)
        {
            if (!IsApplied) throw new AccountingDomainException("The allocation is not applied.");
            charge.Release(Amount);
            credit.Release(Amount);
            IsApplied = false;
            IsDeleted = true;
        }
    }
}
