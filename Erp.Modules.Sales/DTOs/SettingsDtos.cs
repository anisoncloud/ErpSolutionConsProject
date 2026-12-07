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
        public decimal DiscountLimitPercent { get; set; } = 5;
        public Entities.CreditLimitAction CreditLimitAction { get; set; } = Entities.CreditLimitAction.Block;
        public int QuotationValidDays { get; set; } = 30;
        public decimal PosPriceTolerance { get; set; } = 0.01m;
        public int? PosWalkInPartyId { get; set; }
        public string? PosCashAccount { get; set; }
        public string? PosCardAccount { get; set; }
        public string? PosWalletAccount { get; set; }
        public string? ReceiptHeader { get; set; }
        public string? ReceiptFooter { get; set; }
    }
}
