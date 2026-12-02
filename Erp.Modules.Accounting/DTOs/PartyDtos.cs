using Erp.Modules.Accounting.Enums;

namespace Erp.Modules.Accounting.DTOs
{
    public class PartyDto
    {
        public int Id { get; set; }
        public PartyKind Kind { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? ContactPerson { get; set; }
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public string? Address { get; set; }
        public string? Tin { get; set; }
        public string? Bin { get; set; }
        public decimal CreditLimit { get; set; }
        public int PaymentTermsDays { get; set; }
        public int ControlAccountId { get; set; }
        public string? ControlAccountName { get; set; }
        public bool IsActive { get; set; } = true;
        /// <summary>Set when the customer came from, or was linked to, a CRM company.</summary>
        public int? CrmCompanyId { get; set; }
        /// <summary>Charges not yet settled, less unallocated credits (the party's advances). Negative = we hold their money.</summary>
        public decimal Balance { get; set; }
    }

    public class OpenItemDto
    {
        public int Id { get; set; }
        public int PartyId { get; set; }
        public string? PartyName { get; set; }
        public int VoucherId { get; set; }
        public string VoucherNo { get; set; } = string.Empty;
        public VoucherType VoucherType { get; set; }
        public DateTime DocumentDate { get; set; }
        public DateTime DueDate { get; set; }
        public bool IsCharge { get; set; }
        public decimal OriginalAmount { get; set; }
        public decimal OutstandingAmount { get; set; }
        public ItemStatus Status { get; set; }
        public int DaysOverdue { get; set; }
    }

    public class PartyStatementDto
    {
        public PartyDto Party { get; set; } = new();
        public List<OpenItemDto> Items { get; set; } = new();
        public decimal Charges => Items.Where(i => i.IsCharge).Sum(i => i.OutstandingAmount);
        public decimal Advances => Items.Where(i => !i.IsCharge).Sum(i => i.OutstandingAmount);
        public decimal Net => Charges - Advances;
    }

    public class AgingRowDto
    {
        public int PartyId { get; set; }
        public string PartyName { get; set; } = string.Empty;
        public decimal NotDue { get; set; }
        public decimal Days1To30 { get; set; }
        public decimal Days31To60 { get; set; }
        public decimal Days61To90 { get; set; }
        public decimal Over90 { get; set; }
        public decimal Advances { get; set; }
        public decimal Total => NotDue + Days1To30 + Days31To60 + Days61To90 + Over90;
        public decimal Net => Total - Advances;
    }

    public class AgingReportDto
    {
        public PartyKind Kind { get; set; }
        public DateTime AsOf { get; set; }
        public List<AgingRowDto> Rows { get; set; } = new();
        /// <summary>What the control accounts say in the ledger, to compare with the sub-ledger.</summary>
        public decimal ControlAccountBalance { get; set; }
        public decimal SubledgerNet => Rows.Sum(r => r.Net);
        public decimal Difference => ControlAccountBalance - SubledgerNet;
    }

    public class ManualAllocationDto
    {
        public int CreditItemId { get; set; }
        public int ChargeItemId { get; set; }
        public decimal Amount { get; set; }
    }
}
