using Erp.Core;
using Erp.Modules.PurchaseInventory.Enums;

namespace Erp.Modules.PurchaseInventory.Entities
{
    /// <summary>What arrived against one order line. The unit cost is the order price, frozen when the line is recorded.</summary>
    public record ReceiptLineInput(int OrderLineId, int ProductId, decimal DeliveredQuantity, decimal UnitCost);

    /// <summary>The inspector's decision on a receipt line: what is accepted; the rest is rejected.</summary>
    public record InspectionLineInput(int LineId, decimal AcceptedQuantity, string? RejectionReason);

    /// <summary>
    /// A goods received note against one purchase order. Draft (delivered quantities), inspected (accepted and rejected),
    /// posted (accepted goods enter stock and count on the order). A posted receipt is undone only by reversing it.
    /// </summary>
    public class GoodsReceipt : BaseEntity
    {
        private readonly List<GoodsReceiptLine> _lines = new();

        private GoodsReceipt() { }

        public string Number { get; private set; } = string.Empty;
        public int OrderId { get; private set; }
        public int SupplierId { get; private set; }
        public int WarehouseId { get; private set; }
        public DateTime ReceiptDate { get; private set; }
        /// <summary>The supplier's delivery note or challan number.</summary>
        public string? DeliveryNote { get; private set; }
        public string? Notes { get; private set; }
        public GoodsReceiptStatus Status { get; private set; } = GoodsReceiptStatus.Draft;
        public string? InspectedBy { get; private set; }
        public DateTime? InspectedAt { get; private set; }
        public string? PostedBy { get; private set; }
        public DateTime? PostedAt { get; private set; }
        public string? CancelReason { get; private set; }
        public string? ReversalReason { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();
        public IReadOnlyCollection<GoodsReceiptLine> Lines => _lines;

        public bool IsPending => Status is GoodsReceiptStatus.Draft or GoodsReceiptStatus.Inspected;

        public static GoodsReceipt Create(string number, int orderId, int supplierId, int warehouseId, DateTime receiptDate, DateTime orderDate,
            string? deliveryNote, string? notes, DateTime today, string? by)
        {
            if (string.IsNullOrWhiteSpace(number)) throw new PiDomainException("The receipt number is required.");
            if (orderId <= 0 || supplierId <= 0) throw new PiDomainException("A goods receipt needs a purchase order.");
            var grn = new GoodsReceipt { Number = number, OrderId = orderId, SupplierId = supplierId, CreatedBy = by };
            grn.SetHeader(warehouseId, receiptDate, orderDate, deliveryNote, notes, today, by);
            return grn;
        }

        private void RequireDraft()
        {
            if (Status != GoodsReceiptStatus.Draft) throw new PiDomainException("Only a draft receipt can be changed.");
        }

        public void SetHeader(int warehouseId, DateTime receiptDate, DateTime orderDate, string? deliveryNote, string? notes, DateTime today, string? by)
        {
            RequireDraft();
            if (warehouseId <= 0) throw new PiDomainException("Choose a warehouse.");
            if (receiptDate.Date > today.Date) throw new PiDomainException("The receipt date cannot be in the future.");
            if (receiptDate.Date < orderDate.Date) throw new PiDomainException("The receipt date cannot be before the order date.");
            if (deliveryNote?.Length > 50) throw new PiDomainException("The delivery note number can be up to 50 characters.");
            if (notes?.Length > 500) throw new PiDomainException("The notes can be up to 500 characters.");
            WarehouseId = warehouseId;
            ReceiptDate = receiptDate.Date;
            DeliveryNote = string.IsNullOrWhiteSpace(deliveryNote) ? null : deliveryNote.Trim();
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
            Touch(by);
        }

        public void SetLines(IEnumerable<ReceiptLineInput> lines, string? by)
        {
            RequireDraft();
            var list = lines.ToList();
            if (list.Count == 0) throw new PiDomainException("Enter the quantity delivered on at least one line.");
            if (list.Select(l => l.OrderLineId).Distinct().Count() != list.Count) throw new PiDomainException("An order line can appear only once on a receipt.");
            if (list.Any(l => l.DeliveredQuantity <= 0)) throw new PiDomainException("Every delivered quantity must be greater than zero.");
            foreach (var gone in _lines.Where(e => list.All(l => l.OrderLineId != e.OrderLineId)).ToList()) _lines.Remove(gone);
            foreach (var l in list)
            {
                var existing = _lines.FirstOrDefault(e => e.OrderLineId == l.OrderLineId);
                if (existing is null)
                    _lines.Add(new GoodsReceiptLine { OrderLineId = l.OrderLineId, ProductId = l.ProductId, DeliveredQuantity = l.DeliveredQuantity, UnitCost = l.UnitCost, CreatedBy = by });
                else { existing.DeliveredQuantity = l.DeliveredQuantity; existing.UnitCost = l.UnitCost; }
            }
            Touch(by);
        }

        /// <summary>Records the inspection of every line. It can be repeated until the receipt is posted.</summary>
        public void Inspect(IEnumerable<InspectionLineInput> results, string? by, DateTime now)
        {
            if (!IsPending) throw new PiDomainException("Only a receipt that is not posted can be inspected.");
            if (_lines.Count == 0) throw new PiDomainException("There is nothing to inspect.");
            var map = new Dictionary<int, InspectionLineInput>();
            foreach (var r in results) map[r.LineId] = r;
            // Validate everything first so a refused inspection leaves the receipt as it was.
            foreach (var line in _lines)
            {
                if (!map.TryGetValue(line.Id, out var r)) throw new PiDomainException("Every line must be inspected.");
                if (r.AcceptedQuantity < 0 || r.AcceptedQuantity > line.DeliveredQuantity)
                    throw new PiDomainException("The accepted quantity must be between zero and the delivered quantity.");
                var reason = (r.RejectionReason ?? "").Trim();
                if (r.AcceptedQuantity < line.DeliveredQuantity && reason.Length < 3) throw new PiDomainException("Say why goods were rejected.");
                if (reason.Length > 300) throw new PiDomainException("The rejection reason can be up to 300 characters.");
            }
            foreach (var line in _lines)
            {
                var r = map[line.Id];
                line.AcceptedQuantity = r.AcceptedQuantity;
                line.RejectionReason = r.AcceptedQuantity < line.DeliveredQuantity ? r.RejectionReason!.Trim() : null;
            }
            Status = GoodsReceiptStatus.Inspected;
            InspectedBy = by;
            InspectedAt = now;
            Touch(by);
        }

        public void MarkPosted(string? by, DateTime now)
        {
            if (Status != GoodsReceiptStatus.Inspected) throw new PiDomainException("Inspect the goods before posting the receipt.");
            Status = GoodsReceiptStatus.Posted;
            PostedBy = by;
            PostedAt = now;
            Touch(by);
        }

        public void Cancel(string reason, string? by)
        {
            if (!IsPending) throw new PiDomainException("Only a receipt that is not posted can be cancelled.");
            CancelReason = Rules.Reason(reason, "cancel");
            Status = GoodsReceiptStatus.Cancelled;
            Touch(by);
        }

        public void MarkReversed(string reason, string? by)
        {
            if (Status != GoodsReceiptStatus.Posted) throw new PiDomainException("Only a posted receipt can be reversed.");
            ReversalReason = Rules.Reason(reason, "reverse the receipt");
            Status = GoodsReceiptStatus.Reversed;
            Touch(by);
        }

        private void Touch(string? by) { UpdatedBy = by; UpdatedAt = DateTime.UtcNow; }
    }

    public class GoodsReceiptLine : BaseEntity
    {
        public int ReceiptId { get; set; }
        public int OrderLineId { get; set; }
        public int ProductId { get; set; }
        public decimal DeliveredQuantity { get; set; }
        public decimal AcceptedQuantity { get; internal set; }
        public decimal RejectedQuantity => DeliveredQuantity - AcceptedQuantity;
        public string? RejectionReason { get; internal set; }
        public decimal UnitCost { get; set; }
    }
}
