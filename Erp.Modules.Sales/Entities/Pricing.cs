using Erp.Core;

namespace Erp.Modules.Sales.Entities
{
    /// <summary>
    /// The price agreed with one customer for one service item, from <see cref="ValidFrom"/> to <see cref="ValidTo"/> (both days included,
    /// open-ended when null). A service can only be sold at such a price. The prices of one customer and item form a timeline without
    /// overlaps: a new price ends the one before it, so the old rows stay as history.
    /// </summary>
    public class CustomerPrice : BaseEntity
    {
        public int CustomerId { get; private set; }
        /// <summary>Purchase &amp; Inventory product id (soft link).</summary>
        public int ProductId { get; private set; }
        public decimal Price { get; private set; }
        public bool PriceIncludesVat { get; private set; }
        /// <summary>Accounting's output VAT code; null uses the product's, then the Sales default.</summary>
        public int? VatCodeId { get; private set; }
        public DateTime ValidFrom { get; private set; }
        public DateTime? ValidTo { get; private set; }
        public string? Note { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

        private CustomerPrice() { }

        public static CustomerPrice Create(int customerId, int productId, decimal price, bool includesVat, int? vatCodeId, DateTime validFrom, string? note, string? by)
        {
            var p = new CustomerPrice { CustomerId = customerId, ProductId = productId, ValidFrom = validFrom.Date, CreatedBy = by };
            p.Set(price, includesVat, vatCodeId, note, by);
            return p;
        }

        /// <summary>Corrects the price of a row that starts on the same day as the new one.</summary>
        public void Set(decimal price, bool includesVat, int? vatCodeId, string? note, string? by)
        {
            if (price < 0) throw new SalesDomainException("The price cannot be negative.");
            if (note is not null && note.Trim().Length > 200) throw new SalesDomainException("The note is limited to 200 characters.");
            Price = decimal.Round(price, 4);
            PriceIncludesVat = includesVat;
            VatCodeId = vatCodeId;
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }

        public bool IsValidOn(DateTime date) => ValidFrom <= date.Date && (ValidTo is null || ValidTo >= date.Date);

        /// <summary>Ends the price on <paramref name="lastDay"/> (included).</summary>
        public void End(DateTime lastDay, string? by)
        {
            if (lastDay.Date < ValidFrom) throw new SalesDomainException($"A price cannot end before it starts ({ValidFrom:dd MMM yyyy}).");
            ValidTo = lastDay.Date;
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }
    }
}
