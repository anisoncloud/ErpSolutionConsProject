using Erp.Core;
using Erp.Modules.PurchaseInventory.Enums;

namespace Erp.Modules.PurchaseInventory.Entities
{
    public class Warehouse : BaseEntity
    {
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Address { get; set; }
        /// <summary>Sales may take stock below zero here (PI's own issues and adjustments never can).</summary>
        public bool AllowNegativeSales { get; set; } = true;
    }

    /// <summary>
    /// Quantity and value of one product in one warehouse, valued at weighted average cost.
    /// Change it only through its methods, and write a <see cref="StockMovement"/> for every change.
    /// </summary>
    public class StockBalance : BaseEntity
    {
        public int ProductId { get; set; }
        public int WarehouseId { get; set; }
        public decimal Quantity { get; private set; }
        public decimal Value { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

        public decimal AverageCost => Quantity == 0 ? 0 : Math.Round(Value / Quantity, 4, MidpointRounding.AwayFromZero);

        /// <summary>Adds goods at their purchase cost and returns the value added.</summary>
        public decimal Receive(decimal quantity, decimal unitCost)
        {
            if (quantity <= 0) throw new PiDomainException("The quantity must be greater than zero.");
            if (unitCost < 0) throw new PiDomainException("The cost cannot be negative.");
            var value = Money(quantity * unitCost);
            Quantity += quantity;
            Value += value;
            UpdatedAt = DateTime.UtcNow;
            return value;
        }

        /// <summary>
        /// Takes received goods out again, at the cost they came in at, and returns the value removed. If that is more than the
        /// stock is now worth, the current average is used instead; emptying the stock always removes all the value.
        /// </summary>
        public decimal TakeBack(decimal quantity, decimal unitCost)
        {
            if (quantity <= 0) throw new PiDomainException("The quantity must be greater than zero.");
            if (quantity > Quantity) throw new PiDomainException($"Only {Quantity:N2} is in stock, so {quantity:N2} cannot be taken back.");
            var value = Money(quantity * unitCost);
            if (quantity == Quantity) value = Value;
            else if (value > Value) value = Money(quantity * AverageCost);
            Quantity -= quantity;
            Value -= value;
            UpdatedAt = DateTime.UtcNow;
            return value;
        }

        /// <summary>Takes goods out at the average cost and returns the value removed. Stock never goes below zero.</summary>
        public decimal Issue(decimal quantity, string productCode = "this product")
        {
            if (quantity <= 0) throw new PiDomainException("The quantity must be greater than zero.");
            if (quantity > Quantity) throw new PiDomainException($"Only {Quantity:N2} of {productCode} is in stock here; {quantity:N2} is needed.");
            // From the exact ratio, not the rounded average, so that emptying the stock leaves no value behind.
            var value = quantity == Quantity ? Value : Money(Value * quantity / Quantity);
            Quantity -= quantity;
            Value -= value;
            UpdatedAt = DateTime.UtcNow;
            return value;
        }

        /// <summary>
        /// Takes goods out for a sale. Below zero is allowed: the units are costed at the current average (also when the balance is
        /// already negative), or at <paramref name="fallbackUnitCost"/> (the last purchase cost) when nothing is in stock.
        /// </summary>
        public decimal IssueForSale(decimal quantity, decimal fallbackUnitCost)
        {
            if (quantity <= 0) throw new PiDomainException("The quantity must be greater than zero.");
            decimal value;
            if (quantity == Quantity) value = Value;
            else if (Quantity != 0) value = Money(Value * quantity / Quantity);
            else value = Value + Money(quantity * Math.Max(fallbackUnitCost, 0));
            Quantity -= quantity;
            Value -= value;
            UpdatedAt = DateTime.UtcNow;
            return value;
        }

        /// <summary>
        /// For goods coming in (<paramref name="quantity"/> worth <paramref name="value"/>) while the balance is below zero: the cost
        /// difference for the units that were sold short. Units sold short were costed at the average of the time; once goods arrive
        /// they really cost what the new goods cost. What is left in stock is valued at the incoming cost, and while the balance stays
        /// below zero the shortfall keeps its average. Positive: the sold units cost more than charged (more cost of sales).
        /// Call before adding the goods, then <see cref="ApplyCorrection"/> after.
        /// </summary>
        public decimal ShortfallCorrection(decimal quantity, decimal value)
        {
            if (Quantity >= 0 || quantity <= 0) return 0;
            var after = Quantity + quantity;
            var target = after >= 0 ? Money(value * after / quantity) : Money(Value * after / Quantity);
            return Value + value - target;
        }

        public void ApplyCorrection(decimal correction)
        {
            Value -= correction;
            UpdatedAt = DateTime.UtcNow;
        }

        /// <summary>Returns issued goods with exactly the value they left with.</summary>
        public void PutBack(decimal quantity, decimal value)
        {
            if (quantity <= 0) throw new PiDomainException("The quantity must be greater than zero.");
            if (value < 0) throw new PiDomainException("The value cannot be negative.");
            Quantity += quantity;
            Value += value;
            UpdatedAt = DateTime.UtcNow;
        }

        private static decimal Money(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>One change to stock. Append-only. Quantity and value are signed: negative leaves the warehouse.</summary>
    public class StockMovement : BaseEntity
    {
        public int ProductId { get; set; }
        public int WarehouseId { get; set; }
        public DateTime Date { get; set; }
        public StockMovementType Type { get; set; }
        public decimal Quantity { get; set; }
        public decimal UnitCost { get; set; }
        public decimal Value { get; set; }
        public decimal BalanceQuantity { get; set; }
        public decimal BalanceValue { get; set; }
        /// <summary>The id of the document that caused it: a goods receipt, issue or adjustment, as <see cref="Type"/> says.</summary>
        public int ReferenceId { get; set; }
        public string ReferenceNumber { get; set; } = string.Empty;
        /// <summary>Set by another module (Sales) so that sending the same line twice moves stock once. Unique when present.</summary>
        public string? SourceKey { get; set; }
    }
}
