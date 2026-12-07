using Erp.Core.Contracts.Inventory;

namespace Erp.Modules.Sales.DTOs
{
    public class InvoiceLineEditDto
    {
        public int SalesOrderLineId { get; set; }
        public decimal Quantity { get; set; }
        // Shown on the form only.
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string UnitCode { get; set; } = string.Empty;
        public CatalogItemKind Kind { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal Ordered { get; set; }
        public decimal Delivered { get; set; }
        public decimal Invoiced { get; set; }
        /// <summary>Goods delivered and services ordered, not invoiced yet.</summary>
        public decimal ToInvoice { get; set; }
    }

    public class InvoiceEditDto
    {
        public int Id { get; set; }
        public int SalesOrderId { get; set; }
        public string? OrderNumber { get; set; }
        public string? CustomerName { get; set; }
        public int PaymentTermsDays { get; set; }
        public bool OrderVatOverridden { get; set; }
        public DateTime InvoiceDate { get; set; } = DateTime.Today;
        public string? Notes { get; set; }
        public List<InvoiceLineEditDto> Lines { get; set; } = new();
    }

    /// <summary>An invoice as listed on its order.</summary>
    public record InvoiceRefDto(int Id, string Number, DateTime InvoiceDate, string Status, decimal Total);
}
