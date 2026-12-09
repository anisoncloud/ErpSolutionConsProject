using Erp.Core;
using Erp.Core.Contracts.Inventory;
using Erp.Modules.Sales.Services;

namespace Erp.Modules.Sales.Entities
{
    public enum QuotationStatus { Draft = 1, Sent = 2, Accepted = 3, Rejected = 4, Cancelled = 5 }

    public enum SalesOrderStatus { Draft = 1, Submitted = 2, Approved = 3, PartiallyDelivered = 4, Delivered = 5, Closed = 6, Cancelled = 7 }

    /// <summary>A line with its price and VAT worked out, ready to be stored as sold.</summary>
    public record PricedLine(int ProductId, string ProductCode, string ProductName, string UnitCode, CatalogItemKind Kind, decimal Quantity,
        decimal UnitPrice, bool PriceIncludesVat, decimal Discount, int VatCodeId, decimal VatRatePercent, int? CustomerPriceId,
        decimal Net, decimal Vat, decimal Total);

    internal static class DocumentRules
    {
        /// <summary>Maker-checker: the person who prepared a document cannot approve it, unless they hold the self-approval permission.</summary>
        public static void CheckApprover(string? createdBy, string? approver, bool canSelfApprove)
        {
            if (string.IsNullOrWhiteSpace(approver)) throw new SalesDomainException("The approver is not known.");
            if (!canSelfApprove && string.Equals(createdBy, approver, StringComparison.OrdinalIgnoreCase))
                throw new SalesDomainException("You prepared this document, so someone else must approve it.");
        }

        public static string Reason(string? reason, string what, int max = 300)
        {
            var r = (reason ?? "").Trim();
            if (r.Length < 3) throw new SalesDomainException($"A reason is required to {what}.");
            if (r.Length > max) throw new SalesDomainException($"The reason can be up to {max} characters.");
            return r;
        }

        public static string? Text(string? value, int max, string field)
        {
            if (value is not null && value.Trim().Length > max) throw new SalesDomainException($"{field} can be up to {max} characters.");
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }
    }

    /// <summary>
    /// What every sales line keeps: the item, and its price and VAT <b>as sold</b>. Later price or VAT changes never alter a saved line.
    /// <see cref="UnitPrice"/> and <see cref="Discount"/> include VAT when <see cref="PriceIncludesVat"/>.
    /// </summary>
    public abstract class SalesLine : BaseEntity
    {
        public int ProductId { get; private set; }
        public string ProductCode { get; private set; } = string.Empty;
        public string ProductName { get; private set; } = string.Empty;
        public string UnitCode { get; private set; } = string.Empty;
        public CatalogItemKind Kind { get; private set; }
        public decimal Quantity { get; private set; }
        public decimal UnitPrice { get; private set; }
        public bool PriceIncludesVat { get; private set; }
        public decimal Discount { get; private set; }
        public int VatCodeId { get; private set; }
        public decimal VatRatePercent { get; private set; }
        /// <summary>The customer price a service line was priced from.</summary>
        public int? CustomerPriceId { get; private set; }
        public decimal Net { get; private set; }
        public decimal Vat { get; private set; }
        public decimal Total { get; private set; }

        internal void Apply(PricedLine p, string? by)
        {
            ProductId = p.ProductId; ProductCode = p.ProductCode; ProductName = p.ProductName; UnitCode = p.UnitCode; Kind = p.Kind;
            Quantity = p.Quantity; UnitPrice = p.UnitPrice; PriceIncludesVat = p.PriceIncludesVat; Discount = p.Discount;
            VatCodeId = p.VatCodeId; VatRatePercent = p.VatRatePercent; CustomerPriceId = p.CustomerPriceId;
            Net = p.Net; Vat = p.Vat; Total = p.Total;
            CreatedBy ??= by;
        }

        public PricedLine ToPriced() => new(ProductId, ProductCode, ProductName, UnitCode, Kind, Quantity, UnitPrice, PriceIncludesVat, Discount,
            VatCodeId, VatRatePercent, CustomerPriceId, Net, Vat, Total);
    }

    /// <summary>
    /// The header every sales document shares: customer, totals and the invoice-level VAT. <see cref="CalculatedVat"/> is what the rates
    /// give; <see cref="Vat"/> is what is charged. They differ only with custom VAT, which records who changed it, when and why.
    /// </summary>
    public abstract class SalesDocument : BaseEntity
    {
        public string Number { get; protected set; } = string.Empty;
        public int CustomerId { get; protected set; }
        public DateTime DocumentDate { get; protected set; }
        public string? Notes { get; protected set; }
        public decimal Net { get; private set; }
        public decimal CalculatedVat { get; private set; }
        public decimal Vat { get; private set; }
        public decimal Total { get; private set; }
        public bool VatOverridden { get; private set; }
        public decimal? VatOverrideRate { get; private set; }
        public decimal? VatOverrideAmount { get; private set; }
        public string? VatOverrideReason { get; private set; }
        public string? VatOverrideBy { get; private set; }
        public DateTime? VatOverrideAt { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

        protected abstract IEnumerable<SalesLine> AllLines { get; }

        /// <summary>The custom VAT in force, to recalculate with.</summary>
        public VatOverride? CurrentOverride => VatOverridden ? new VatOverride(VatOverrideRate, VatOverrideAmount) : null;

        protected void ApplyTotals(VatResult result, VatOverride? custom, string? reason, string? by, DateTime now)
        {
            if (custom is not null)
            {
                var r = DocumentRules.Reason(reason, "change the VAT");
                // Keep who and when only when the custom VAT itself changes.
                if (!VatOverridden || VatOverrideRate != custom.RatePercent || VatOverrideAmount != custom.Amount)
                {
                    VatOverrideBy = by;
                    VatOverrideAt = now;
                }
                VatOverrideRate = custom.RatePercent;
                VatOverrideAmount = custom.Amount;
                VatOverrideReason = r;
            }
            else
            {
                VatOverrideRate = null; VatOverrideAmount = null; VatOverrideReason = null; VatOverrideBy = null; VatOverrideAt = null;
            }
            VatOverridden = custom is not null;
            Net = result.Net;
            CalculatedVat = result.CalculatedVat;
            Vat = result.Vat;
            Total = result.Total;
        }

        protected void Touch(string? by)
        {
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }

        /// <summary>
        /// Net and VAT by rate, from the lines (as calculated, before a typed VAT amount). Under a custom rate every line was charged that
        /// rate, so there is one group.
        /// </summary>
        public IReadOnlyList<VatRateSummary> VatByRate() =>
            AllLines.GroupBy(l => VatOverrideRate ?? l.VatRatePercent).OrderBy(g => g.Key)
                .Select(g => new VatRateSummary(g.Key, g.Sum(l => l.Net), g.Sum(l => l.Vat))).ToList();
    }

    public class QuotationLine : SalesLine
    {
        public int QuotationId { get; set; }
    }

    /// <summary>A price offer to a customer or prospect. Sent, then accepted (which creates a draft order at the quoted prices) or rejected.</summary>
    public class Quotation : SalesDocument
    {
        private readonly List<QuotationLine> _lines = new();

        private Quotation() { }

        public DateTime ValidUntil { get; private set; }
        public QuotationStatus Status { get; private set; } = QuotationStatus.Draft;
        public DateTime? SentAt { get; private set; }
        public DateTime? AcceptedAt { get; private set; }
        public int? SalesOrderId { get; private set; }
        public string? RejectReason { get; private set; }
        public string? CancelReason { get; private set; }
        public IReadOnlyCollection<QuotationLine> Lines => _lines;
        protected override IEnumerable<SalesLine> AllLines => _lines;

        public bool IsExpired(DateTime today) => Status is QuotationStatus.Draft or QuotationStatus.Sent && ValidUntil < today.Date;

        public static Quotation Create(string number, int customerId, DateTime date, DateTime validUntil, string? notes, string? by)
        {
            if (string.IsNullOrWhiteSpace(number)) throw new SalesDomainException("The quotation number is required.");
            var q = new Quotation { Number = number, DocumentDate = date.Date, CreatedBy = by };
            q.SetHeader(customerId, validUntil, notes, by, creating: true);
            return q;
        }

        private void RequireDraft()
        {
            if (Status != QuotationStatus.Draft) throw new SalesDomainException("Only a draft quotation can be changed.");
        }

        public void SetHeader(int customerId, DateTime validUntil, string? notes, string? by, bool creating = false)
        {
            if (!creating) RequireDraft();
            if (customerId <= 0) throw new SalesDomainException("Choose a customer.");
            if (validUntil.Date < DocumentDate) throw new SalesDomainException("A quotation cannot expire before its date.");
            CustomerId = customerId;
            ValidUntil = validUntil.Date;
            Notes = DocumentRules.Text(notes, 1000, "The notes");
            Touch(by);
        }

        public void SetLines(IReadOnlyList<PricedLine> lines, VatResult totals, VatOverride? custom, string? reason, string? by, DateTime now)
        {
            RequireDraft();
            if (lines.Count == 0) throw new SalesDomainException("Add at least one item.");
            _lines.Clear();
            foreach (var p in lines)
            {
                var line = new QuotationLine();
                line.Apply(p, by);
                _lines.Add(line);
            }
            ApplyTotals(totals, custom, reason, by, now);
            Touch(by);
        }

        public void Send(DateTime today, string? by)
        {
            RequireDraft();
            if (_lines.Count == 0) throw new SalesDomainException("Add at least one item before sending.");
            if (IsExpired(today)) throw new SalesDomainException("This quotation has expired. Change its valid-until date first.");
            Status = QuotationStatus.Sent;
            SentAt = today.Date;
            Touch(by);
        }

        public void Accept(int salesOrderId, DateTime today, string? by)
        {
            if (Status != QuotationStatus.Sent) throw new SalesDomainException("Only a sent quotation can be accepted.");
            if (IsExpired(today)) throw new SalesDomainException("This quotation has expired, so it cannot be accepted. Make a new one.");
            Status = QuotationStatus.Accepted;
            AcceptedAt = today.Date;
            SalesOrderId = salesOrderId;
            Touch(by);
        }

        public void Reject(string reason, string? by)
        {
            if (Status != QuotationStatus.Sent) throw new SalesDomainException("Only a sent quotation can be marked as rejected.");
            RejectReason = DocumentRules.Reason(reason, "record the rejection");
            Status = QuotationStatus.Rejected;
            Touch(by);
        }

        public void Cancel(string reason, string? by)
        {
            if (Status is not (QuotationStatus.Draft or QuotationStatus.Sent)) throw new SalesDomainException("This quotation can no longer be cancelled.");
            CancelReason = DocumentRules.Reason(reason, "cancel");
            Status = QuotationStatus.Cancelled;
            Touch(by);
        }
    }

    /// <summary>
    /// A line of a sales order. <see cref="DeliveredQuantity"/> and <see cref="InvoicedQuantity"/> are filled by deliveries and invoices
    /// (slice 5); the row version guards them against two documents taking the same quantity at once.
    /// </summary>
    public class SalesOrderLine : SalesLine
    {
        public int SalesOrderId { get; set; }
        public decimal DeliveredQuantity { get; set; }
        public decimal InvoicedQuantity { get; set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();
    }

    /// <summary>
    /// A customer's order: draft, submitted, approved by someone else (which makes a prospect an Accounting customer), then delivered and
    /// invoiced. Prices are those of the lines as saved, or of the quotation it came from.
    /// </summary>
    public class SalesOrder : SalesDocument
    {
        private readonly List<SalesOrderLine> _lines = new();

        private SalesOrder() { }

        public DateTime? ExpectedDate { get; private set; }
        public int PaymentTermsDays { get; private set; }
        public string? DeliveryAddress { get; private set; }
        public string? CustomerReference { get; private set; }
        public int? QuotationId { get; private set; }
        public SalesOrderStatus Status { get; private set; } = SalesOrderStatus.Draft;
        public DateTime? SubmittedAt { get; private set; }
        public string? ApprovedBy { get; private set; }
        public DateTime? ApprovedAt { get; private set; }
        public string? RejectionReason { get; private set; }
        public string? CancelReason { get; private set; }
        public IReadOnlyCollection<SalesOrderLine> Lines => _lines;
        protected override IEnumerable<SalesLine> AllLines => _lines;

        public static SalesOrder Create(string number, int customerId, DateTime date, DateTime? expectedDate, int paymentTermsDays, string? deliveryAddress,
            string? customerReference, string? notes, string? by, int? quotationId = null)
        {
            if (string.IsNullOrWhiteSpace(number)) throw new SalesDomainException("The order number is required.");
            var o = new SalesOrder { Number = number, DocumentDate = date.Date, CreatedBy = by, QuotationId = quotationId };
            o.SetHeader(customerId, expectedDate, paymentTermsDays, deliveryAddress, customerReference, notes, by, creating: true);
            return o;
        }

        private void RequireDraft()
        {
            if (Status != SalesOrderStatus.Draft) throw new SalesDomainException("Only a draft order can be changed.");
        }

        public void SetHeader(int customerId, DateTime? expectedDate, int paymentTermsDays, string? deliveryAddress, string? customerReference,
            string? notes, string? by, bool creating = false)
        {
            if (!creating) RequireDraft();
            if (customerId <= 0) throw new SalesDomainException("Choose a customer.");
            if (QuotationId is not null && !creating && customerId != CustomerId)
                throw new SalesDomainException("An order made from a quotation keeps the quotation's customer.");
            if (expectedDate is DateTime d && d.Date < DocumentDate) throw new SalesDomainException("The delivery date cannot be before the order date.");
            if (paymentTermsDays is < 0 or > 365) throw new SalesDomainException("Payment terms must be between 0 and 365 days.");
            CustomerId = customerId;
            ExpectedDate = expectedDate?.Date;
            PaymentTermsDays = paymentTermsDays;
            DeliveryAddress = DocumentRules.Text(deliveryAddress, 300, "The delivery address");
            CustomerReference = DocumentRules.Text(customerReference, 60, "The customer's reference");
            Notes = DocumentRules.Text(notes, 1000, "The notes");
            Touch(by);
        }

        public void SetLines(IReadOnlyList<PricedLine> lines, VatResult totals, VatOverride? custom, string? reason, string? by, DateTime now)
        {
            RequireDraft();
            if (lines.Count == 0) throw new SalesDomainException("Add at least one item.");
            _lines.Clear();
            foreach (var p in lines)
            {
                var line = new SalesOrderLine();
                line.Apply(p, by);
                _lines.Add(line);
            }
            ApplyTotals(totals, custom, reason, by, now);
            Touch(by);
        }

        public void Submit(string? by, DateTime now)
        {
            RequireDraft();
            if (_lines.Count == 0) throw new SalesDomainException("Add at least one item before submitting.");
            Status = SalesOrderStatus.Submitted;
            SubmittedAt = now;
            RejectionReason = null;
            Touch(by);
        }

        public void Approve(string? by, bool canSelfApprove, DateTime now)
        {
            if (Status != SalesOrderStatus.Submitted) throw new SalesDomainException("Only a submitted order can be approved.");
            DocumentRules.CheckApprover(CreatedBy, by, canSelfApprove);
            Status = SalesOrderStatus.Approved;
            ApprovedBy = by;
            ApprovedAt = now;
            Touch(by);
        }

        public void Reject(string reason, string? by)
        {
            if (Status != SalesOrderStatus.Submitted) throw new SalesDomainException("Only a submitted order can be sent back.");
            RejectionReason = DocumentRules.Reason(reason, "send it back");
            Status = SalesOrderStatus.Draft;
            SubmittedAt = null;
            Touch(by);
        }

        public void Cancel(string reason, string? by)
        {
            if (Status is not (SalesOrderStatus.Draft or SalesOrderStatus.Submitted or SalesOrderStatus.Approved))
                throw new SalesDomainException("This order can no longer be cancelled.");
            if (_lines.Any(l => l.DeliveredQuantity > 0 || l.InvoicedQuantity > 0))
                throw new SalesDomainException("Part of this order was delivered or invoiced, so it cannot be cancelled.");
            CancelReason = DocumentRules.Reason(reason, "cancel");
            Status = SalesOrderStatus.Cancelled;
            Touch(by);
        }

        public string? CloseReason { get; private set; }

        private SalesOrderLine Line(int lineId) =>
            _lines.FirstOrDefault(l => l.Id == lineId) ?? throw new SalesDomainException("A line is not on this order.");

        /// <summary>Goods of this order delivered (posting a delivery).</summary>
        public void RegisterDelivery(int lineId, decimal quantity)
        {
            if (Status is not (SalesOrderStatus.Approved or SalesOrderStatus.PartiallyDelivered))
                throw new SalesDomainException("Only an approved order that is not fully delivered can be delivered.");
            var line = Line(lineId);
            if (line.Kind == Core.Contracts.Inventory.CatalogItemKind.Service) throw new SalesDomainException($"{line.ProductCode} is a service: it is invoiced, not delivered.");
            if (quantity <= 0) throw new SalesDomainException("A delivered quantity must be greater than zero.");
            if (quantity > line.Quantity - line.DeliveredQuantity)
                throw new SalesDomainException($"Only {line.Quantity - line.DeliveredQuantity:0.####} of {line.ProductCode} is still to deliver.");
            line.DeliveredQuantity += quantity;
            RefreshDeliveryStatus();
        }

        /// <summary>A delivery was reversed: its quantity is to deliver again, unless already invoiced.</summary>
        public void ReverseDelivery(int lineId, decimal quantity)
        {
            if (Status is SalesOrderStatus.Cancelled) throw new SalesDomainException("The order is cancelled.");
            var line = Line(lineId);
            if (quantity > line.DeliveredQuantity) throw new SalesDomainException($"Only {line.DeliveredQuantity:0.####} of {line.ProductCode} was delivered.");
            if (line.DeliveredQuantity - quantity < line.InvoicedQuantity)
                throw new SalesDomainException($"{line.ProductCode} is already invoiced, so its delivery cannot be reversed. Cancel or credit the invoice first.");
            line.DeliveredQuantity -= quantity;
            RefreshDeliveryStatus();
        }

        /// <summary>What can still be invoiced on a line: goods as far as delivered, services as far as ordered.</summary>
        public static decimal Invoiceable(SalesOrderLine line) =>
            (line.Kind == Core.Contracts.Inventory.CatalogItemKind.Service ? line.Quantity : line.DeliveredQuantity) - line.InvoicedQuantity;

        /// <summary>An invoice was posted for this quantity of the line.</summary>
        public void RegisterInvoice(int lineId, decimal quantity)
        {
            if (Status is not (SalesOrderStatus.Approved or SalesOrderStatus.PartiallyDelivered or SalesOrderStatus.Delivered or SalesOrderStatus.Closed))
                throw new SalesDomainException("Only an approved order can be invoiced.");
            var line = Line(lineId);
            if (quantity <= 0) throw new SalesDomainException("An invoiced quantity must be greater than zero.");
            var open = Invoiceable(line);
            if (quantity > open)
                throw new SalesDomainException(line.Kind == Core.Contracts.Inventory.CatalogItemKind.Service
                    ? $"Only {open:0.####} of {line.ProductCode} is still to invoice."
                    : $"Only {open:0.####} of {line.ProductCode} is delivered and not invoiced yet.");
            line.InvoicedQuantity += quantity;
        }

        /// <summary>Approved, partly delivered or delivered, from what the goods lines show. A closed order stays closed.</summary>
        private void RefreshDeliveryStatus()
        {
            if (Status is not (SalesOrderStatus.Approved or SalesOrderStatus.PartiallyDelivered or SalesOrderStatus.Delivered)) return;
            var goods = _lines.Where(l => l.Kind != Core.Contracts.Inventory.CatalogItemKind.Service).ToList();
            if (goods.Count == 0) return;
            Status = goods.All(l => l.DeliveredQuantity >= l.Quantity) ? SalesOrderStatus.Delivered
                : goods.Any(l => l.DeliveredQuantity > 0) ? SalesOrderStatus.PartiallyDelivered
                : SalesOrderStatus.Approved;
        }

        /// <summary>What is left of the goods lines will not be delivered.</summary>
        public void Close(string reason, string? by)
        {
            if (Status is not (SalesOrderStatus.Approved or SalesOrderStatus.PartiallyDelivered))
                throw new SalesDomainException("Only an approved or partly delivered order can be closed.");
            CloseReason = DocumentRules.Reason(reason, "close the order");
            Status = SalesOrderStatus.Closed;
            Touch(by);
        }

        /// <summary>Approved orders not cancelled or closed still commit the customer's credit.</summary>
        public bool IsOpen => Status is SalesOrderStatus.Approved or SalesOrderStatus.PartiallyDelivered or SalesOrderStatus.Delivered;
    }
}
