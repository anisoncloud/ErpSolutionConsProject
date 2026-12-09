using Erp.Core;
using Erp.Core.Contracts.Inventory;

namespace Erp.Modules.Sales.Entities
{
    public enum DeliveryStatus { Draft = 1, Posted = 2, Cancelled = 3, Reversed = 4 }

    public record DeliveryLineInput(int SalesOrderLineId, decimal Quantity);

    /// <summary>
    /// Goods leaving for a customer against an approved order, from one warehouse (<c>DN-</c>). Posting takes them out of stock through
    /// Purchase &amp; Inventory (below zero where the warehouse allows it) and records each line's cost. <see cref="DeliveryDate"/> is
    /// the document's date; the stock moves on <see cref="StockDate"/>, the server's date when posted. Reversed only as a whole, and only
    /// while nothing of it is invoiced.
    /// </summary>
    public class Delivery : BaseEntity
    {
        private readonly List<DeliveryLine> _lines = new();

        private Delivery() { }

        public string Number { get; private set; } = string.Empty;
        public int SalesOrderId { get; private set; }
        public int CustomerId { get; private set; }
        public int WarehouseId { get; private set; }
        public DateTime DeliveryDate { get; private set; }
        public string? Notes { get; private set; }
        public DeliveryStatus Status { get; private set; } = DeliveryStatus.Draft;
        public DateTime? StockDate { get; private set; }
        public string? PostedBy { get; private set; }
        public DateTime? PostedAt { get; private set; }
        public string? CancelReason { get; private set; }
        public string? ReverseReason { get; private set; }
        public string? ReversedBy { get; private set; }
        public DateTime? ReverseStockDate { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();
        public IReadOnlyCollection<DeliveryLine> Lines => _lines;

        public decimal TotalCost => _lines.Sum(l => l.Cost);

        public static Delivery Create(string number, SalesOrder order, int warehouseId, DateTime deliveryDate, string? notes, DateTime today, string? by)
        {
            if (string.IsNullOrWhiteSpace(number)) throw new SalesDomainException("The delivery number is required.");
            var d = new Delivery { Number = number, SalesOrderId = order.Id, CustomerId = order.CustomerId, CreatedBy = by };
            d.SetHeader(order, warehouseId, deliveryDate, notes, today, by, creating: true);
            return d;
        }

        private void RequireDraft()
        {
            if (Status != DeliveryStatus.Draft) throw new SalesDomainException("Only a draft delivery can be changed.");
        }

        public void SetHeader(SalesOrder order, int warehouseId, DateTime deliveryDate, string? notes, DateTime today, string? by, bool creating = false)
        {
            if (!creating) RequireDraft();
            if (warehouseId <= 0) throw new SalesDomainException("Choose the warehouse the goods leave from.");
            if (deliveryDate.Date > today.Date) throw new SalesDomainException("A delivery cannot be dated in the future.");
            if (deliveryDate.Date < order.DocumentDate) throw new SalesDomainException("A delivery cannot be dated before its order.");
            WarehouseId = warehouseId;
            DeliveryDate = deliveryDate.Date;
            Notes = DocumentRules.Text(notes, 1000, "The notes");
            Touch(by);
        }

        /// <summary>Lines with a quantity of zero are left out. Quantities are checked against the order when posting.</summary>
        public void SetLines(SalesOrder order, IEnumerable<DeliveryLineInput> lines, string? by)
        {
            RequireDraft();
            var list = lines.Where(l => l.Quantity != 0).ToList();
            if (list.Count == 0) throw new SalesDomainException("Enter a quantity on at least one line.");
            if (list.Select(l => l.SalesOrderLineId).Distinct().Count() != list.Count) throw new SalesDomainException("An order line can appear only once.");
            _lines.Clear();
            foreach (var l in list)
            {
                if (l.Quantity < 0) throw new SalesDomainException("A quantity cannot be negative.");
                var ol = order.Lines.FirstOrDefault(x => x.Id == l.SalesOrderLineId) ?? throw new SalesDomainException("A line is not on this order.");
                if (ol.Kind == CatalogItemKind.Service) throw new SalesDomainException($"{ol.ProductCode} is a service: it is invoiced, not delivered.");
                if (l.Quantity > ol.Quantity - ol.DeliveredQuantity)
                    throw new SalesDomainException($"Only {ol.Quantity - ol.DeliveredQuantity:0.####} of {ol.ProductCode} is still to deliver.");
                _lines.Add(new DeliveryLine
                {
                    SalesOrderLineId = ol.Id, ProductId = ol.ProductId, ProductCode = ol.ProductCode, ProductName = ol.ProductName,
                    UnitCode = ol.UnitCode, Kind = ol.Kind, Quantity = l.Quantity, CreatedBy = by
                });
            }
            Touch(by);
        }

        public void Post(DateTime stockDate, DateTime now, string? by)
        {
            RequireDraft();
            if (_lines.Count == 0) throw new SalesDomainException("Enter a quantity on at least one line.");
            Status = DeliveryStatus.Posted;
            StockDate = stockDate.Date;
            PostedBy = by;
            PostedAt = now;
            Touch(by);
        }

        public void SetCost(int lineId, decimal cost, bool stocked)
        {
            var line = _lines.First(l => l.Id == lineId);
            line.Cost = cost;
            line.Stocked = stocked;
        }

        public void Cancel(string reason, string? by)
        {
            RequireDraft();
            CancelReason = DocumentRules.Reason(reason, "cancel");
            Status = DeliveryStatus.Cancelled;
            Touch(by);
        }

        public void Reverse(string reason, DateTime stockDate, string? by)
        {
            if (Status != DeliveryStatus.Posted) throw new SalesDomainException("Only a posted delivery can be reversed.");
            ReverseReason = DocumentRules.Reason(reason, "reverse the delivery");
            Status = DeliveryStatus.Reversed;
            ReversedBy = by;
            ReverseStockDate = stockDate.Date;
            Touch(by);
        }

        private void Touch(string? by)
        {
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }
    }

    public class DeliveryLine : BaseEntity
    {
        public int DeliveryId { get; set; }
        public int SalesOrderLineId { get; set; }
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string UnitCode { get; set; } = string.Empty;
        public CatalogItemKind Kind { get; set; }
        public decimal Quantity { get; set; }
        /// <summary>False when the item is not stocked: nothing left the stock and there is no cost.</summary>
        public bool Stocked { get; set; }
        /// <summary>The stock value that left, as Purchase &amp; Inventory costed it. A reversal puts exactly this back.</summary>
        public decimal Cost { get; set; }
    }
}
