using Erp.Modules.Accounting.Enums;

namespace Erp.Modules.Accounting.DTOs
{
    public class TaxCodeDto
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public TaxKind Kind { get; set; }
        public decimal RatePercent { get; set; }
        public DateTime EffectiveFrom { get; set; } = new DateTime(DateTime.Today.Year, 7, 1);
        public DateTime? EffectiveTo { get; set; }
        public int? LedgerAccountId { get; set; }
        public string? LedgerAccountName { get; set; }
        public TaxRounding Rounding { get; set; } = TaxRounding.Nearest;
        public string? Notes { get; set; }
        public bool IsActive { get; set; } = true;
    }

    /// <summary>A posted tax line, for the registers. Amounts are signed: credit notes reduce them.</summary>
    public class TaxRegisterRowDto
    {
        public DateTime Date { get; set; }
        public int VoucherId { get; set; }
        public string VoucherNo { get; set; } = string.Empty;
        public VoucherType VoucherType { get; set; }
        public string? Reference { get; set; }
        public string? PartyName { get; set; }
        public string? PartyTin { get; set; }
        public string? PartyBin { get; set; }
        public string TaxCode { get; set; } = string.Empty;
        public TaxKind Kind { get; set; }
        public decimal Rate { get; set; }
        public decimal Base { get; set; }
        public decimal Tax { get; set; }
    }

    public class TaxRegisterDto
    {
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public TaxKind? Kind { get; set; }
        public List<TaxRegisterRowDto> Rows { get; set; } = new();
        public decimal TotalBase => Rows.Sum(r => r.Base);
        public decimal TotalTax => Rows.Sum(r => r.Tax);
    }

    public class VatSummaryDto
    {
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public decimal OutputVat { get; set; }
        public decimal OutputBase { get; set; }
        public decimal InputVat { get; set; }
        public decimal InputBase { get; set; }
        /// <summary>Output minus input: positive is payable, negative is carried forward / refundable.</summary>
        public decimal NetPayable => OutputVat - InputVat;
        public decimal Ait { get; set; }
        public decimal Tds { get; set; }
        public decimal Vds { get; set; }
        /// <summary>Balance sitting in each tax ledger now (what is still to be paid to / recovered from the authority).</summary>
        public List<TaxLedgerBalanceDto> Ledgers { get; set; } = new();
    }

    public class TaxLedgerBalanceDto
    {
        public string AccountName { get; set; } = string.Empty;
        public TaxKind Kind { get; set; }
        /// <summary>Positive = we owe it (liability) or it is recoverable (asset), by the account's own side.</summary>
        public decimal Balance { get; set; }
    }

    /// <summary>Raw posted tax line as read from the database.</summary>
    public class TaxLineRow
    {
        public int VoucherId { get; set; }
        public string VoucherNo { get; set; } = string.Empty;
        public VoucherType VoucherType { get; set; }
        public DateTime VoucherDate { get; set; }
        public string? Reference { get; set; }
        public int? PartyId { get; set; }
        public int TaxCodeId { get; set; }
        public decimal? TaxBase { get; set; }
        public decimal? TaxRate { get; set; }
        public decimal Debit { get; set; }
        public decimal Credit { get; set; }
    }
}
