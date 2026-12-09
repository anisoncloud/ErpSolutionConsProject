namespace Erp.Modules.Sales.DTOs
{
    public enum CustomerStage
    {
        /// <summary>Not sold to on credit yet; not in Accounting.</summary>
        Prospect = 1,
        /// <summary>Has an Accounting customer party.</summary>
        Customer = 2
    }

    public class CustomerListItemDto
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? ContactPerson { get; set; }
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public bool IsActive { get; set; }
        public bool IsWalkIn { get; set; }
        public bool FromCrm { get; set; }
        public CustomerStage Stage { get; set; }
    }

    public class CustomerContactDto
    {
        public string? Name { get; set; }
        public string? Designation { get; set; }
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public bool IsPrimary { get; set; }
    }

    public class CustomerEditDto
    {
        public int Id { get; set; }
        /// <summary>Blank on a new customer: a code is given (CUS-00001).</summary>
        public string? Code { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Address { get; set; }
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public string? Tin { get; set; }
        public string? Bin { get; set; }
        public decimal CreditLimit { get; set; }
        public int PaymentTermsDays { get; set; } = 30;
        public string? Notes { get; set; }
        public bool IsActive { get; set; } = true;
        /// <summary>Save even though another customer has the same phone number.</summary>
        public bool AllowDuplicatePhone { get; set; }
        public bool IsWalkIn { get; set; }
        public int? CrmCompanyId { get; set; }
        public CustomerStage Stage { get; set; } = CustomerStage.Prospect;
        public List<CustomerContactDto> Contacts { get; set; } = new();
    }

    public class CustomerDetailsDto : CustomerEditDto
    {
        public int? AccountingPartyId { get; set; }
        public DateTime? BecameCustomerAt { get; set; }
        public Guid ClientId { get; set; }
        public string? CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    /// <summary>Another customer with the same phone number.</summary>
    public record CustomerMatchDto(int Id, string Code, string Name, string? Phone, bool IsActive);

    /// <summary>A CRM company offered for the directory, with the directory customer it already is (if any).</summary>
    public record CrmCompanyChoice(int CrmCompanyId, string Name, string? Phone, string? Email, string? Address, bool IsActive, int? CustomerId);

    public record CustomerImportResult(int Imported, int Linked, int Skipped, IReadOnlyList<string> Messages);
}
