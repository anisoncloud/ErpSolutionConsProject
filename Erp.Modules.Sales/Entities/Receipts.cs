using Erp.Core;

namespace Erp.Modules.Sales.Entities
{
    public enum ReceiptMethod { Cash = 1, BankTransfer = 2, Cheque = 3, MobileWallet = 4, Card = 5 }

    public enum CustomerReceiptStatus { Draft = 1, Posted = 2, Cancelled = 3 }

    /// <summary>
    /// Part of a receipt matched to an invoice of the same customer. Chosen on a draft receipt (applied when it is posted) or on a posted
    /// receipt's money left over (applied at once). Sent to Accounting as its own match once both documents are posted there.
    /// </summary>
    public class ReceiptAllocation : BaseEntity
    {
        public int CustomerReceiptId { get; set; }
        public int SalesInvoiceId { get; set; }
        public decimal Amount { get; set; }
        public bool IsApplied { get; set; }
        /// <summary>The day it was applied; the match in Accounting carries this date.</summary>
        public DateTime? AppliedOn { get; set; }
    }

    /// <summary>
    /// Money received from a customer (<c>RCV-</c>): method, reference, the Accounting cash or bank account it went to, and the amount. Draft →
    /// Posted (the matches are applied to the invoices, and the buyer becomes an Accounting customer) or Cancelled. What is not matched stays
    /// the customer's advance and can be matched to invoices later.
    /// </summary>
    public class CustomerReceipt : BaseEntity
    {
        private readonly List<ReceiptAllocation> _allocations = new();

        private CustomerReceipt() { }

        public string Number { get; private set; } = string.Empty;
        public int CustomerId { get; private set; }
        public DateTime ReceiptDate { get; private set; }
        public ReceiptMethod Method { get; private set; }
        /// <summary>Cheque number, bank or wallet transaction id.</summary>
        public string? Reference { get; private set; }
        /// <summary>Accounting's cash or bank account code; the name is kept as it was when recorded.</summary>
        public string CashAccountCode { get; private set; } = string.Empty;
        public string CashAccountName { get; private set; } = string.Empty;
        public decimal Amount { get; private set; }
        public string? Notes { get; private set; }
        public CustomerReceiptStatus Status { get; private set; } = CustomerReceiptStatus.Draft;
        public string? PostedBy { get; private set; }
        public DateTime? PostedAt { get; private set; }
        public int? AccountingPartyId { get; private set; }
        public string? CancelReason { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();
        public IReadOnlyCollection<ReceiptAllocation> Allocations => _allocations;

        public decimal Allocated => _allocations.Sum(a => a.Amount);
        /// <summary>The customer's advance from this receipt: posted and not matched.</summary>
        public decimal Unallocated => Status == CustomerReceiptStatus.Posted ? Amount - _allocations.Where(a => a.IsApplied).Sum(a => a.Amount) : 0;

        public static CustomerReceipt Create(string number, int customerId, string? by)
        {
            if (string.IsNullOrWhiteSpace(number)) throw new SalesDomainException("The receipt number is required.");
            if (customerId <= 0) throw new SalesDomainException("Choose a customer.");
            return new CustomerReceipt { Number = number, CustomerId = customerId, CreatedBy = by };
        }

        private void RequireDraft()
        {
            if (Status != CustomerReceiptStatus.Draft) throw new SalesDomainException("Only a draft receipt can be changed.");
        }

        public void SetDetails(int customerId, DateTime date, ReceiptMethod method, string? reference, string cashAccountCode, string cashAccountName,
            decimal amount, string? notes, DateTime today, string? by)
        {
            RequireDraft();
            if (customerId <= 0) throw new SalesDomainException("Choose a customer.");
            if (customerId != CustomerId && _allocations.Count > 0) throw new SalesDomainException("Remove the matches before changing the customer.");
            if (date.Date > today.Date) throw new SalesDomainException("A receipt cannot be dated in the future.");
            if (!Enum.IsDefined(method)) throw new SalesDomainException("Choose how the money was received.");
            if (method is ReceiptMethod.Cheque or ReceiptMethod.BankTransfer or ReceiptMethod.MobileWallet && string.IsNullOrWhiteSpace(reference))
                throw new SalesDomainException("Enter the cheque number or transaction reference.");
            if (string.IsNullOrWhiteSpace(cashAccountCode)) throw new SalesDomainException("Choose the cash or bank account the money went to.");
            if (amount <= 0) throw new SalesDomainException("The amount must be greater than zero.");
            if (decimal.Round(amount, 2) != amount) throw new SalesDomainException("The amount can have at most 2 decimals.");
            CustomerId = customerId;
            ReceiptDate = date.Date;
            Method = method;
            Reference = DocumentRules.Text(reference, 60, "The reference");
            CashAccountCode = cashAccountCode.Trim();
            CashAccountName = cashAccountName.Trim();
            Amount = amount;
            Notes = DocumentRules.Text(notes, 1000, "The notes");
            Touch(by);
        }

        /// <summary>The matches of a draft (replacing the earlier ones). Zero amounts are left out.</summary>
        public void SetAllocations(IEnumerable<(int InvoiceId, decimal Amount)> matches, string? by)
        {
            RequireDraft();
            var list = matches.Where(m => m.Amount != 0).ToList();
            Check(list, Amount);
            _allocations.Clear();
            foreach (var (invoiceId, amount) in list)
                _allocations.Add(new ReceiptAllocation { SalesInvoiceId = invoiceId, Amount = amount, CreatedBy = by });
            Touch(by);
        }

        private static void Check(IReadOnlyList<(int InvoiceId, decimal Amount)> list, decimal available)
        {
            if (list.Select(m => m.InvoiceId).Distinct().Count() != list.Count) throw new SalesDomainException("An invoice appears more than once.");
            if (list.Any(m => m.Amount < 0)) throw new SalesDomainException("A matched amount cannot be negative.");
            if (list.Any(m => decimal.Round(m.Amount, 2) != m.Amount)) throw new SalesDomainException("A matched amount can have at most 2 decimals.");
            if (list.Sum(m => m.Amount) > available)
                throw new SalesDomainException($"The matches ({list.Sum(m => m.Amount):N2}) are more than the receipt has to match ({available:N2}).");
        }

        /// <summary>Posting applies the draft's matches on its date. The invoices are paid by the caller.</summary>
        public void Post(int? accountingPartyId, DateTime now, string? by)
        {
            RequireDraft();
            Status = CustomerReceiptStatus.Posted;
            AccountingPartyId = accountingPartyId;
            PostedBy = by;
            PostedAt = now;
            foreach (var a in _allocations) { a.IsApplied = true; a.AppliedOn = ReceiptDate; }
            Touch(by);
        }

        /// <summary>Matches money left over on a posted receipt, applied at once on <paramref name="today"/>. Returns the new matches.</summary>
        public IReadOnlyList<ReceiptAllocation> Match(IEnumerable<(int InvoiceId, decimal Amount)> matches, DateTime today, string? by)
        {
            if (Status != CustomerReceiptStatus.Posted) throw new SalesDomainException("Only a posted receipt's advance can be matched this way.");
            var list = matches.Where(m => m.Amount != 0).ToList();
            if (list.Count == 0) throw new SalesDomainException("Enter an amount for at least one invoice.");
            Check(list, Unallocated);
            var added = list.Select(m => new ReceiptAllocation
            {
                SalesInvoiceId = m.InvoiceId, Amount = m.Amount, IsApplied = true, AppliedOn = today.Date, CreatedBy = by
            }).ToList();
            _allocations.AddRange(added);
            Touch(by);
            return added;
        }

        public void Cancel(string reason, string? by)
        {
            RequireDraft();
            CancelReason = DocumentRules.Reason(reason, "cancel");
            Status = CustomerReceiptStatus.Cancelled;
            Touch(by);
        }

        private void Touch(string? by)
        {
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }
    }
}
