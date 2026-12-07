using Erp.Core.Contracts.Inventory;

namespace Erp.Modules.Sales.DTOs
{
    public class CustomerPriceDto
    {
        public int Id { get; set; }
        public int CustomerId { get; set; }
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public decimal Price { get; set; }
        public bool PriceIncludesVat { get; set; }
        public int? VatCodeId { get; set; }
        public string? VatCodeLabel { get; set; }
        public DateTime ValidFrom { get; set; }
        public DateTime? ValidTo { get; set; }
        public string? Note { get; set; }
        public string? ChangedBy { get; set; }
        /// <summary>Valid today.</summary>
        public bool IsCurrent { get; set; }
    }

    public class CustomerPriceEditDto
    {
        public int CustomerId { get; set; }
        public int ProductId { get; set; }
        public decimal Price { get; set; }
        public bool PriceIncludesVat { get; set; }
        public int? VatCodeId { get; set; }
        public DateTime ValidFrom { get; set; } = DateTime.Today;
        public string? Note { get; set; }
    }

    public enum PriceSource
    {
        /// <summary>The product's one selling price.</summary>
        Product = 1,
        /// <summary>The price agreed with the customer (services).</summary>
        Customer = 2
    }

    /// <summary>
    /// The price to sell one item at, with the VAT that applies. <see cref="UnitPrice"/> includes VAT when <see cref="PriceIncludesVat"/>.
    /// Documents store these values as sold, so later changes never alter them.
    /// </summary>
    public record LinePrice(int ProductId, string ProductCode, string ProductName, string UnitCode, CatalogItemKind Kind, decimal UnitPrice,
        bool PriceIncludesVat, int VatCodeId, decimal VatRatePercent, PriceSource Source, int? CustomerPriceId);
}
