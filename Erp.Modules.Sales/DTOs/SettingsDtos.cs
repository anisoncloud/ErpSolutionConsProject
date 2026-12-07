namespace Erp.Modules.Sales.DTOs
{
    public class SalesSettingsDto
    {
        public string ProductIncomeAccount { get; set; } = string.Empty;
        public string ServiceIncomeAccount { get; set; } = string.Empty;
        public string CostOfSalesAccount { get; set; } = string.Empty;
        public string? SalesDiscountAccount { get; set; }
        public string CashOverShortAccount { get; set; } = string.Empty;
        public int? DefaultVatCodeId { get; set; }
    }
}
