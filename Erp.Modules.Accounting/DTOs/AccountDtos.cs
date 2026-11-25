using Erp.Modules.Accounting.Enums;

namespace Erp.Modules.Accounting.DTOs
{
    public class AccountNodeDto
    {
        public int Id { get; set; }
        public int? ParentId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? NameBn { get; set; }
        public int Level { get; set; }
        public AccountType AccountType { get; set; }
        public NormalBalance NormalBalance { get; set; }
        public bool IsGroup { get; set; }
        public bool IsActive { get; set; }
        public bool IsBankAccount { get; set; }
        public bool IsCashAccount { get; set; }
        public bool IsControlAccount { get; set; }
        public bool IsSystem { get; set; }
        public bool HasPostings { get; set; }
        public string CurrencyCode { get; set; } = "BDT";
        public decimal OpeningBalance { get; set; }
        public List<AccountNodeDto> Children { get; set; } = new();
    }

    /// <summary>Input for creating (Id == 0) or updating an account.</summary>
    public class AccountSaveDto
    {
        public int Id { get; set; }
        public int? ParentId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? NameBn { get; set; }
        public bool IsGroup { get; set; }
        public string CurrencyCode { get; set; } = "BDT";
        public bool IsBankAccount { get; set; }
        public bool IsCashAccount { get; set; }
        public bool IsControlAccount { get; set; }
        public int? TaxCodeId { get; set; }
        public decimal OpeningBalance { get; set; }
        public DateTime? OpeningBalanceDate { get; set; }
    }

    public class ImportResultDto
    {
        public int Created { get; set; }
        public List<string> Errors { get; set; } = new();
        public bool Succeeded => Errors.Count == 0;
    }
}
