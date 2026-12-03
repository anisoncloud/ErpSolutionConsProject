using Erp.Core;
using Erp.Modules.PurchaseInventory.Enums;

namespace Erp.Modules.PurchaseInventory.Entities
{
    public class Warehouse : BaseEntity
    {
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Address { get; set; }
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
        /// <summary>The id of the document that caused it (a goods receipt for both movement types so far).</summary>
        public int ReferenceId { get; set; }
        public string ReferenceNumber { get; set; } = string.Empty;
    }
}
