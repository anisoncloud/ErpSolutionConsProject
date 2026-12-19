using Erp.Core;
using Erp.Modules.PurchaseInventory.Enums;

namespace Erp.Modules.PurchaseInventory.Entities
{
    /// <summary>
    /// One line of a direct purchase. <paramref name="Quantity"/> is in the product's stock unit (CFT, bag, ton, ...);
    /// <paramref name="TruckCount"/>, <paramref name="VehicleNo"/> and <paramref name="ChallanNo"/> only describe how it came.
    /// </summary>
    public record DirectPurchaseLineInput(int ProductId, decimal Quantity, decimal UnitPrice, decimal? TruckCount = null,
        string? VehicleNo = null, string? ChallanNo = null);

    /// <summary>
    /// Goods bought and received in one step, without requisition, RFQ or purchase order: site buying from a supplier, or a
    /// cash purchase from a shop with no supplier record (<see cref="VendorName"/>). Draft, then posted (the goods enter stock
    /// at their price), cancelled, or reversed. With a supplier it may be on credit, which Accounting books as a purchase
    /// owed to that supplier; otherwise it is paid at once from <see cref="CashAccountCode"/>.
    /// <see cref="ProjectId"/> is a construction project (soft link, no foreign key across modules).
    /// </summary>
    public class DirectPurchase : BaseEntity
    {
        public const int MaxLines = 100;
        private readonly List<DirectPurchaseLine> _lines = new();

        private DirectPurchase() { }

        public string Number { get; private set; } = string.Empty;
        public DateTime PurchaseDate { get; private set; }
        public int WarehouseId { get; private set; }
        public int? ProjectId { get; private set; }
        public int? SupplierId { get; private set; }
        /// <summary>Who was paid when there is no supplier record (a shop, a truck owner).</summary>
        public string? VendorName { get; private set; }
        public string? BillNo { get; private set; }
        public DirectPurchasePayment Payment { get; private set; } = DirectPurchasePayment.Cash;
        /// <summary>The cash or bank account paid from, for a cash purchase.</summary>
        public string? CashAccountCode { get; private set; }
        public string? Notes { get; private set; }
        public DirectPurchaseStatus Status { get; private set; } = DirectPurchaseStatus.Draft;
        public string? PostedBy { get; private set; }
        public DateTime? PostedAt { get; private set; }
        public string? CancelReason { get; private set; }
        public string? ReversalReason { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();
        public IReadOnlyCollection<DirectPurchaseLine> Lines => _lines;

        public decimal Total => _lines.Sum(l => l.Amount);

        public static DirectPurchase Create(string number, DateTime date, int warehouseId, int? projectId, int? supplierId, string? vendorName,
            string? billNo, DirectPurchasePayment payment, string? cashAccountCode, string? notes, DateTime today, string? by)
        {
            if (string.IsNullOrWhiteSpace(number)) throw new PiDomainException("The purchase number is required.");
            var purchase = new DirectPurchase { Number = number, CreatedBy = by };
            purchase.SetHeader(date, warehouseId, projectId, supplierId, vendorName, billNo, payment, cashAccountCode, notes, today, by);
            return purchase;
        }

        private void RequireDraft()
        {
            if (Status != DirectPurchaseStatus.Draft) throw new PiDomainException("Only a draft purchase can be changed.");
        }

        public void SetHeader(DateTime date, int warehouseId, int? projectId, int? supplierId, string? vendorName, string? billNo,
            DirectPurchasePayment payment, string? cashAccountCode, string? notes, DateTime today, string? by)
        {
            RequireDraft();
            if (warehouseId <= 0) throw new PiDomainException("Choose the store the goods go into.");
            if (!Enum.IsDefined(payment)) throw new PiDomainException("Choose how it is paid.");
            if (supplierId is <= 0) supplierId = null;
            if (projectId is <= 0) projectId = null;
            var vendor = StockDocumentRules.Optional(vendorName, "The seller's name", 150);
            if (supplierId is null && vendor is null) throw new PiDomainException("Choose a supplier, or write who was paid (shop or seller).");
            if (supplierId is not null) vendor = null;
            if (payment == DirectPurchasePayment.Credit && supplierId is null)
                throw new PiDomainException("Only a purchase from a supplier in the directory can be on credit. Without one, it is paid in cash.");
            var cash = StockDocumentRules.Optional(cashAccountCode, "The cash account", 50);
            if (payment == DirectPurchasePayment.Cash && cash is null) throw new PiDomainException("Choose the cash or bank account it was paid from.");

            PurchaseDate = StockDocumentRules.Date(date, today);
            WarehouseId = warehouseId;
            ProjectId = projectId;
            SupplierId = supplierId;
            VendorName = vendor;
            BillNo = StockDocumentRules.Optional(billNo, "The bill or memo number", 50);
            Payment = payment;
            CashAccountCode = payment == DirectPurchasePayment.Cash ? cash : null;
            Notes = StockDocumentRules.Optional(notes, "The notes", 500);
            Touch(by);
        }

        /// <summary>The same product may appear on several lines (two trucks at different prices). Lines are replaced as a whole.</summary>
        public void SetLines(IEnumerable<DirectPurchaseLineInput> lines, string? by)
        {
            RequireDraft();
            var list = lines.ToList();
            if (list.Count == 0) throw new PiDomainException("Add at least one product.");
            if (list.Count > MaxLines) throw new PiDomainException($"A purchase can have up to {MaxLines} lines.");
            if (list.Any(l => l.ProductId <= 0)) throw new PiDomainException("Choose a product on every line.");
            if (list.Any(l => l.Quantity <= 0)) throw new PiDomainException("Every quantity must be greater than zero.");
            if (list.Any(l => l.UnitPrice < 0)) throw new PiDomainException("A price cannot be negative.");
            if (list.Any(l => l.TruckCount is < 0)) throw new PiDomainException("A truck count cannot be negative.");

            _lines.Clear();
            var n = 0;
            foreach (var l in list)
            {
                _lines.Add(new DirectPurchaseLine
                {
                    LineNo = ++n, ProductId = l.ProductId, Quantity = l.Quantity, UnitPrice = l.UnitPrice,
                    Amount = Math.Round(l.Quantity * l.UnitPrice, 2, MidpointRounding.AwayFromZero),
                    TruckCount = l.TruckCount is 0 ? null : l.TruckCount,
                    VehicleNo = StockDocumentRules.Optional(l.VehicleNo, "A vehicle number", 30),
                    ChallanNo = StockDocumentRules.Optional(l.ChallanNo, "A challan number", 50),
                    CreatedBy = by
                });
            }
            Touch(by);
        }

        public void MarkPosted(string? by, DateTime now)
        {
            RequireDraft();
            if (_lines.Count == 0) throw new PiDomainException("Add at least one product before posting.");
            Status = DirectPurchaseStatus.Posted;
            PostedBy = by;
            PostedAt = now;
            Touch(by);
        }

        public void Cancel(string reason, string? by)
        {
            RequireDraft();
            CancelReason = Rules.Reason(reason, "cancel");
            Status = DirectPurchaseStatus.Cancelled;
            Touch(by);
        }

        public void MarkReversed(string reason, string? by)
        {
            if (Status != DirectPurchaseStatus.Posted) throw new PiDomainException("Only a posted purchase can be reversed.");
            ReversalReason = Rules.Reason(reason, "reverse the purchase");
            Status = DirectPurchaseStatus.Reversed;
            Touch(by);
        }

        private void Touch(string? by) { UpdatedBy = by; UpdatedAt = DateTime.UtcNow; }
    }

    public class DirectPurchaseLine : BaseEntity
    {
        public int PurchaseId { get; set; }
        public int LineNo { get; set; }
        public int ProductId { get; set; }
        /// <summary>In the product's stock unit.</summary>
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal Amount { get; set; }
        /// <summary>How many trucks (or loads) brought it; may be a fraction.</summary>
        public decimal? TruckCount { get; set; }
        public string? VehicleNo { get; set; }
        public string? ChallanNo { get; set; }
    }
}
