using Erp.Core;

namespace Erp.Modules.Sales.Entities
{
    public record CustomerContactInput(string Name, string? Designation, string? Phone, string? Email, bool IsPrimary);

    /// <summary>
    /// An entry of the sales customer directory. It comes from a CRM company (<see cref="CrmCompanyId"/>), is entered in the back office,
    /// or is created at the POS. It starts as a <b>prospect</b> and becomes a <b>customer</b> when Accounting gets a customer party for it
    /// (on its first confirmed order or credit sale); <see cref="AccountingPartyId"/> links the two (a soft link, no foreign key across
    /// modules). The walk-in customer (<see cref="IsWalkIn"/>) is for anonymous cash sales and is never promoted.
    /// </summary>
    public class Customer : BaseEntity
    {
        public const string WalkInCode = "WALK-IN";
        private readonly List<CustomerContact> _contacts = new();

        public string Code { get; private set; } = string.Empty;
        public string Name { get; private set; } = string.Empty;
        public string? Address { get; private set; }
        public string? Phone { get; private set; }
        /// <summary>The phone's digits only, for finding the same customer however the number was typed.</summary>
        public string? PhoneKey { get; private set; }
        public string? Email { get; private set; }
        public string? Tin { get; private set; }
        public string? Bin { get; private set; }
        /// <summary>Zero means no limit.</summary>
        public decimal CreditLimit { get; private set; }
        public int PaymentTermsDays { get; private set; }
        public string? Notes { get; private set; }
        public bool IsWalkIn { get; private set; }
        public int? CrmCompanyId { get; private set; }
        public int? AccountingPartyId { get; private set; }
        public DateTime? BecameCustomerAt { get; private set; }
        /// <summary>Unique id given where the customer was created: by the server, or later by a POS device working offline.</summary>
        public Guid ClientId { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();
        public IReadOnlyCollection<CustomerContact> Contacts => _contacts;

        public bool IsProspect => AccountingPartyId is null;
        public CustomerContact? PrimaryContact => _contacts.Where(c => !c.IsDeleted).OrderByDescending(c => c.IsPrimary).ThenBy(c => c.Id).FirstOrDefault();

        private Customer() { }

        public static Customer Create(string code, string name, Guid? clientId, string? by)
        {
            var c = new Customer { CreatedBy = by, ClientId = clientId is { } g && g != Guid.Empty ? g : Guid.NewGuid() };
            c.SetIdentity(code, name);
            return c;
        }

        public static Customer CreateWalkIn(string? by)
        {
            var c = Create(WalkInCode, "Walk-in customer", null, by);
            c.IsWalkIn = true;
            return c;
        }

        public void SetDetails(string code, string name, string? address, string? phone, string? email, string? tin, string? bin,
            decimal creditLimit, int paymentTermsDays, string? notes, string? by)
        {
            SetIdentity(IsWalkIn ? WalkInCode : code, name);
            Check(address, 300, "Address"); Check(phone, 30, "Phone"); Check(email, 100, "Email");
            Check(tin, 30, "TIN"); Check(bin, 30, "BIN"); Check(notes, 1000, "Notes");
            if (creditLimit < 0) throw new SalesDomainException("The credit limit cannot be negative.");
            if (paymentTermsDays is < 0 or > 365) throw new SalesDomainException("Payment terms must be between 0 and 365 days.");
            Address = Clean(address); Phone = Clean(phone); PhoneKey = KeyOf(phone); Email = Clean(email);
            Tin = Clean(tin); Bin = Clean(bin); Notes = Clean(notes);
            CreditLimit = decimal.Round(creditLimit, 4);
            PaymentTermsDays = paymentTermsDays;
            Touch(by);
        }

        /// <summary>Replaces the contact list. At most one primary; if none is marked, the first one is.</summary>
        public void SetContacts(IReadOnlyList<CustomerContactInput> contacts, string? by)
        {
            var list = contacts.Where(c => !string.IsNullOrWhiteSpace(c.Name)).ToList();
            if (list.Count(c => c.IsPrimary) > 1) throw new SalesDomainException("Only one contact can be the primary contact.");
            foreach (var c in list)
            {
                if (c.Name.Trim().Length > 100) throw new SalesDomainException("A contact name is limited to 100 characters.");
                Check(c.Designation, 100, "Designation"); Check(c.Phone, 30, "Contact phone"); Check(c.Email, 100, "Contact email");
            }
            var primaryIndex = list.FindIndex(c => c.IsPrimary);
            if (primaryIndex < 0 && list.Count > 0) primaryIndex = 0;

            _contacts.Clear();
            for (var i = 0; i < list.Count; i++)
            {
                var c = list[i];
                _contacts.Add(new CustomerContact
                {
                    Name = c.Name.Trim(), Designation = Clean(c.Designation), Phone = Clean(c.Phone), Email = Clean(c.Email),
                    IsPrimary = i == primaryIndex, CreatedBy = by
                });
            }
            Touch(by);
        }

        /// <summary>Records the CRM company this customer stands for. Idempotent for the same company; another is refused.</summary>
        public void LinkCrm(int crmCompanyId, string? by)
        {
            if (IsWalkIn) throw new SalesDomainException("The walk-in customer cannot be linked to a CRM company.");
            if (crmCompanyId <= 0) throw new SalesDomainException("The CRM company is not valid.");
            if (CrmCompanyId == crmCompanyId) return;
            if (CrmCompanyId is not null) throw new SalesDomainException("This customer is already linked to another CRM company.");
            CrmCompanyId = crmCompanyId;
            Touch(by);
        }

        /// <summary>Records that Accounting knows this customer. Idempotent for the same party; another party is refused.</summary>
        public void MarkCustomer(int accountingPartyId, DateTime at, string? by)
        {
            if (IsWalkIn) throw new SalesDomainException("The walk-in customer is not added to Accounting.");
            if (accountingPartyId <= 0) throw new SalesDomainException("The Accounting customer is not valid.");
            if (AccountingPartyId == accountingPartyId) return;
            if (AccountingPartyId is not null) throw new SalesDomainException("This customer is already linked to another Accounting customer.");
            AccountingPartyId = accountingPartyId;
            BecameCustomerAt = at;
            Touch(by);
        }

        public void SetActive(bool active, string? by)
        {
            if (IsWalkIn && !active) throw new SalesDomainException("The walk-in customer cannot be deactivated.");
            IsActive = active;
            Touch(by);
        }

        /// <summary>Digits only; null when there are fewer than 5 (too short to identify anyone).</summary>
        public static string? KeyOf(string? phone)
        {
            if (string.IsNullOrWhiteSpace(phone)) return null;
            var digits = new string(phone.Where(char.IsDigit).ToArray());
            return digits.Length < 5 ? null : digits;
        }

        private void Touch(string? by)
        {
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }

        private void SetIdentity(string code, string name)
        {
            if (string.IsNullOrWhiteSpace(code) || code.Trim().Length > 20)
                throw new SalesDomainException("The customer code is required (up to 20 characters).");
            if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 150)
                throw new SalesDomainException("The customer name is required (up to 150 characters).");
            Code = code.Trim().ToUpperInvariant();
            Name = name.Trim();
        }

        private static void Check(string? value, int max, string field)
        {
            if (value is not null && value.Trim().Length > max) throw new SalesDomainException($"{field} is limited to {max} characters.");
        }

        private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>A person to talk to at a customer.</summary>
    public class CustomerContact : BaseEntity
    {
        public int CustomerId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Designation { get; set; }
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public bool IsPrimary { get; set; }
    }
}
