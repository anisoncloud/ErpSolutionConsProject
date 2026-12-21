using Erp.Core;
using Erp.Modules.Construction.Enums;

namespace Erp.Modules.Construction.Entities
{
    /// <summary>A contractor or labour sardar who takes work on the sites (mason, rod binding, electric, sanitary, paint, ...).</summary>
    public class Contractor : BaseEntity
    {
        private Contractor() { }

        /// <summary>CTR-00001, given on creation.</summary>
        public string Code { get; private set; } = string.Empty;
        public string Name { get; private set; } = string.Empty;
        public string? Trade { get; private set; }
        public string? Phone { get; private set; }
        public string? NationalId { get; private set; }
        public string? Address { get; private set; }
        public string? Notes { get; private set; }

        public static Contractor Create(string code, string name, string? trade, string? phone, string? nationalId, string? address, string? notes, string? by)
        {
            var c = new Contractor { Code = Text.Required(code, "The code", 20), CreatedBy = by };
            c.Update(name, trade, phone, nationalId, address, notes, true, by);
            return c;
        }

        public void Update(string name, string? trade, string? phone, string? nationalId, string? address, string? notes, bool active, string? by)
        {
            Name = Text.Required(name, "The name", 150);
            Trade = Text.Optional(trade, "The trade", 100);
            Phone = Text.Optional(phone, "The phone", 30);
            NationalId = Text.Optional(nationalId, "The national ID", 30);
            Address = Text.Optional(address, "The address", 300);
            Notes = Text.Optional(notes, "The notes", 500);
            IsActive = active;
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }
    }

    /// <summary>
    /// A piece of work given to a contractor on a project, e.g. "Rod binding, 3rd floor slab", for an agreed amount (zero when
    /// paid as billed). Bills and payments are recorded against it. Open, Completed (payments still allowed, no new bills) or
    /// Cancelled (only while nothing is posted against it).
    /// </summary>
    public class ContractorWorkOrder : BaseEntity
    {
        private ContractorWorkOrder() { }

        public string Number { get; private set; } = string.Empty;
        public int ProjectId { get; private set; }
        public int ContractorId { get; private set; }
        public string Description { get; private set; } = string.Empty;
        public string? WorkArea { get; private set; }
        public decimal AgreedAmount { get; private set; }
        public DateTime StartDate { get; private set; }
        public DateTime? EndDate { get; private set; }
        public string? Notes { get; private set; }
        public WorkOrderStatus Status { get; private set; } = WorkOrderStatus.Open;
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

        public static ContractorWorkOrder Create(string number, int projectId, int contractorId, string description, string? workArea,
            decimal agreedAmount, DateTime startDate, DateTime? endDate, string? notes, string? by)
        {
            if (string.IsNullOrWhiteSpace(number)) throw new ConstructionDomainException("The work order number is required.");
            if (projectId <= 0) throw new ConstructionDomainException("Choose the project.");
            if (contractorId <= 0) throw new ConstructionDomainException("Choose the contractor.");
            var wo = new ContractorWorkOrder { Number = number, ProjectId = projectId, ContractorId = contractorId, CreatedBy = by };
            wo.Update(description, workArea, agreedAmount, startDate, endDate, notes, by);
            return wo;
        }

        /// <summary>The project and contractor are fixed; the terms may change while the work is open (extra work, variations).</summary>
        public void Update(string description, string? workArea, decimal agreedAmount, DateTime startDate, DateTime? endDate, string? notes, string? by)
        {
            if (Status == WorkOrderStatus.Cancelled) throw new ConstructionDomainException("A cancelled work order cannot be changed.");
            if (agreedAmount < 0) throw new ConstructionDomainException("The agreed amount cannot be negative.");
            if (endDate is DateTime e && e.Date < startDate.Date) throw new ConstructionDomainException("The end date cannot be before the start date.");
            Description = Text.Required(description, "The work", 200);
            WorkArea = Text.Optional(workArea, "The work area", 100);
            AgreedAmount = Math.Round(agreedAmount, 2, MidpointRounding.AwayFromZero);
            StartDate = startDate.Date;
            EndDate = endDate?.Date;
            Notes = Text.Optional(notes, "The notes", 500);
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }

        public void SetStatus(WorkOrderStatus status, string? by)
        {
            if (Status == WorkOrderStatus.Cancelled) throw new ConstructionDomainException("A cancelled work order cannot be reopened.");
            Status = status;
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }
    }

    /// <summary>
    /// A contractor's bill (work done, owed to them) or a payment to them (an advance when it is more than what is billed so far),
    /// against a work order. Draft, then posted (which sends the journal to Accounting), cancelled, or reversed once Accounting
    /// no longer holds its voucher.
    /// </summary>
    public class ContractorTransaction : BaseEntity
    {
        private ContractorTransaction() { }

        public ContractorTransactionKind Kind { get; private set; }
        public string Number { get; private set; } = string.Empty;
        public int WorkOrderId { get; private set; }
        public DateTime TransactionDate { get; private set; }
        public decimal Amount { get; private set; }
        /// <summary>Payments: the cash or bank account paid from.</summary>
        public string? PaymentAccountCode { get; private set; }
        /// <summary>The contractor's bill number, or the cheque or receipt number of a payment.</summary>
        public string? Reference { get; private set; }
        public string? Notes { get; private set; }
        public ContractorTransactionStatus Status { get; private set; } = ContractorTransactionStatus.Draft;
        public string? PostedBy { get; private set; }
        public DateTime? PostedAt { get; private set; }
        public string? CancelReason { get; private set; }
        public string? ReversalReason { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

        public static ContractorTransaction Create(ContractorTransactionKind kind, string number, int workOrderId, DateTime date, decimal amount,
            string? paymentAccountCode, string? reference, string? notes, DateTime today, string? by)
        {
            if (string.IsNullOrWhiteSpace(number)) throw new ConstructionDomainException("The number is required.");
            if (workOrderId <= 0) throw new ConstructionDomainException("Choose the work order.");
            var t = new ContractorTransaction { Kind = kind, Number = number, WorkOrderId = workOrderId, CreatedBy = by };
            t.Update(date, amount, paymentAccountCode, reference, notes, today, by);
            return t;
        }

        public void Update(DateTime date, decimal amount, string? paymentAccountCode, string? reference, string? notes, DateTime today, string? by)
        {
            RequireDraft();
            if (date.Date > today.Date) throw new ConstructionDomainException("The date cannot be in the future.");
            if (amount <= 0) throw new ConstructionDomainException("The amount must be greater than zero.");
            TransactionDate = date.Date;
            Amount = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
            PaymentAccountCode = Kind == ContractorTransactionKind.Payment
                ? Text.Required(paymentAccountCode, "The cash or bank account paid from", 50)
                : null;
            Reference = Text.Optional(reference, "The reference", 50);
            Notes = Text.Optional(notes, "The notes", 500);
            Touch(by);
        }

        private void RequireDraft()
        {
            if (Status != ContractorTransactionStatus.Draft) throw new ConstructionDomainException("Only a draft can be changed.");
        }

        public void MarkPosted(string? by, DateTime now)
        {
            RequireDraft();
            Status = ContractorTransactionStatus.Posted;
            PostedBy = by;
            PostedAt = now;
            Touch(by);
        }

        public void Cancel(string reason, string? by)
        {
            RequireDraft();
            CancelReason = Text.Reason(reason, "cancel");
            Status = ContractorTransactionStatus.Cancelled;
            Touch(by);
        }

        public void MarkReversed(string reason, string? by)
        {
            if (Status != ContractorTransactionStatus.Posted) throw new ConstructionDomainException("Only a posted entry can be reversed.");
            ReversalReason = Text.Reason(reason, "reverse it");
            Status = ContractorTransactionStatus.Reversed;
            Touch(by);
        }

        private void Touch(string? by) { UpdatedBy = by; UpdatedAt = DateTime.UtcNow; }
    }

    /// <summary>
    /// Construction's Accounting settings (one row): where contractor bills and salaries go. Contractor Payable is an ordinary
    /// liability account (not a control account), and the balance per contractor is kept here in Construction.
    /// </summary>
    public class ConstructionSetting : BaseEntity
    {
        public string? ContractorCostAccount { get; set; }
        public string? ContractorPayableAccount { get; set; }
        /// <summary>Expense debited by salary sheets (with the project as cost center).</summary>
        public string? SalaryAccount { get; set; }
        /// <summary>Asset debited by staff advances and credited by the advance deducted on salary sheets.</summary>
        public string? StaffAdvanceAccount { get; set; }
    }
}
