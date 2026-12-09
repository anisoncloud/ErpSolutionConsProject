using Erp.Core;
using Erp.Modules.Accounting.Enums;

namespace Erp.Modules.Accounting.Entities
{
    /// <summary>A customer or supplier profile. A business that is both has one profile of each kind.</summary>
    public class Party : BaseEntity
    {
        public int? CompanyId { get; private set; }
        /// <summary>
        /// The CRM company this customer was created from or linked to. A soft link (no foreign key, no navigation) so Accounting
        /// works without CRM. Not the tenant id: that is <see cref="CompanyId"/>.
        /// </summary>
        public int? CrmCompanyId { get; private set; }
        /// <summary>
        /// The Purchase &amp; Inventory directory supplier this supplier party was created for (on its first approved purchase order)
        /// or linked to. A soft link, like <see cref="CrmCompanyId"/>.
        /// </summary>
        public int? PurchaseSupplierId { get; private set; }
        /// <summary>
        /// The Sales customer-directory entry this customer party was created for (on its first sale) or linked to. A soft link, like
        /// <see cref="CrmCompanyId"/>.
        /// </summary>
        public int? SalesCustomerId { get; private set; }
        public PartyKind Kind { get; private set; }
        public string Code { get; private set; } = string.Empty;
        public string Name { get; private set; } = string.Empty;
        public string? ContactPerson { get; private set; }
        public string? Phone { get; private set; }
        public string? Email { get; private set; }
        public string? Address { get; private set; }
        public string? Tin { get; private set; }
        public string? Bin { get; private set; }
        /// <summary>Zero means no limit. Only meaningful for customers.</summary>
        public decimal CreditLimit { get; private set; }
        public int PaymentTermsDays { get; private set; }
        /// <summary>The receivable (customer) or payable (supplier) control account this party's documents post to.</summary>
        public int ControlAccountId { get; private set; }
        public Account? ControlAccount { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

        private Party() { }

        public static Party Create(int? companyId, PartyKind kind, string code, string name, Account controlAccount, string? createdBy)
        {
            var party = new Party { CompanyId = companyId, Kind = kind, CreatedBy = createdBy };
            party.SetIdentity(code, name);
            party.SetControlAccount(controlAccount);
            return party;
        }

        public void Update(string code, string name, Account controlAccount, string? contactPerson, string? phone, string? email,
            string? address, string? tin, string? bin, decimal creditLimit, int paymentTermsDays, string? updatedBy, bool hasDocuments)
        {
            // The control account is where documents post, so it is fixed once the party has any.
            if (hasDocuments && controlAccount.Id != ControlAccountId)
                throw new AccountingDomainException("The control account cannot be changed after the party has documents.");
            SetIdentity(code, name);
            SetControlAccount(controlAccount);
            if (creditLimit < 0) throw new AccountingDomainException("The credit limit cannot be negative.");
            if (paymentTermsDays is < 0 or > 365) throw new AccountingDomainException("Payment terms must be between 0 and 365 days.");
            Check(contactPerson, 100, "Contact person"); Check(phone, 30, "Phone"); Check(email, 100, "Email");
            Check(address, 300, "Address"); Check(tin, 30, "TIN"); Check(bin, 30, "BIN");
            ContactPerson = Clean(contactPerson); Phone = Clean(phone); Email = Clean(email);
            Address = Clean(address); Tin = Clean(tin); Bin = Clean(bin);
            CreditLimit = decimal.Round(creditLimit, 4);
            PaymentTermsDays = paymentTermsDays;
            UpdatedBy = updatedBy;
            UpdatedAt = DateTime.UtcNow;
        }

        /// <summary>Links this customer to a CRM company. Idempotent for the same company; a different company is refused.</summary>
        public void LinkCrm(int crmCompanyId, string? by)
        {
            if (Kind != PartyKind.Customer) throw new AccountingDomainException("Only a customer can be linked to a CRM company.");
            if (crmCompanyId <= 0) throw new AccountingDomainException("The CRM company is not valid.");
            if (CrmCompanyId == crmCompanyId) return;
            if (CrmCompanyId is not null) throw new AccountingDomainException("This customer is already linked to another CRM company.");
            CrmCompanyId = crmCompanyId;
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }

        /// <summary>Links this supplier to a Purchase &amp; Inventory directory supplier. Idempotent for the same one; another is refused.</summary>
        public void LinkPurchaseSupplier(int purchaseSupplierId, string? by)
        {
            if (Kind != PartyKind.Supplier) throw new AccountingDomainException("Only a supplier can be linked to a purchase supplier.");
            if (purchaseSupplierId <= 0) throw new AccountingDomainException("The purchase supplier is not valid.");
            if (PurchaseSupplierId == purchaseSupplierId) return;
            if (PurchaseSupplierId is not null) throw new AccountingDomainException("This supplier is already linked to another purchase supplier.");
            PurchaseSupplierId = purchaseSupplierId;
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }

        /// <summary>Links this customer to a Sales directory customer. Idempotent for the same one; another is refused.</summary>
        public void LinkSalesCustomer(int salesCustomerId, string? by)
        {
            if (Kind != PartyKind.Customer) throw new AccountingDomainException("Only a customer can be linked to a sales customer.");
            if (salesCustomerId <= 0) throw new AccountingDomainException("The sales customer is not valid.");
            if (SalesCustomerId == salesCustomerId) return;
            if (SalesCustomerId is not null) throw new AccountingDomainException("This customer is already linked to another sales customer.");
            SalesCustomerId = salesCustomerId;
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }

        /// <summary>
        /// Takes contact details from CRM: the name and contact fields only, never credit limit, terms, TIN/BIN or the control account.
        /// A blank CRM value does not wipe what Accounting already has. Returns whether anything changed.
        /// </summary>
        public bool ApplyCrmContact(string name, string? contactPerson, string? phone, string? email, string? address, string? by) =>
            ApplyContact(name, contactPerson, phone, email, address, by);

        /// <summary>
        /// Takes contact details from another module (CRM, the purchase supplier directory): the name and contact fields only.
        /// A blank value does not wipe what Accounting already has. Returns whether anything changed.
        /// </summary>
        public bool ApplyContact(string name, string? contactPerson, string? phone, string? email, string? address, string? by)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 150)
                throw new AccountingDomainException("The party name is required (up to 150 characters).");
            Check(contactPerson, 100, "Contact person"); Check(phone, 30, "Phone"); Check(email, 100, "Email"); Check(address, 300, "Address");
            var newName = name.Trim();
            var newContact = Clean(contactPerson) ?? ContactPerson;
            var newPhone = Clean(phone) ?? Phone;
            var newEmail = Clean(email) ?? Email;
            var newAddress = Clean(address) ?? Address;
            if (Name == newName && ContactPerson == newContact && Phone == newPhone && Email == newEmail && Address == newAddress) return false;
            Name = newName; ContactPerson = newContact; Phone = newPhone; Email = newEmail; Address = newAddress;
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
            return true;
        }

        public void SetActive(bool active, string? by)
        {
            IsActive = active;
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }

        public DateTime DueDateFor(DateTime documentDate) => documentDate.Date.AddDays(PaymentTermsDays);

        private void SetIdentity(string code, string name)
        {
            if (string.IsNullOrWhiteSpace(code) || code.Trim().Length > 20)
                throw new AccountingDomainException("The party code is required (up to 20 characters).");
            if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 150)
                throw new AccountingDomainException("The party name is required (up to 150 characters).");
            Code = code.Trim().ToUpperInvariant();
            Name = name.Trim();
        }

        /// <summary>Customers post to an asset control account, suppliers to a liability control account.</summary>
        private void SetControlAccount(Account account)
        {
            if (!account.IsControlAccount)
                throw new AccountingDomainException($"'{account.Code} {account.Name}' is not marked as a control account.");
            if (account.IsGroup || !account.IsActive)
                throw new AccountingDomainException($"'{account.Code} {account.Name}' cannot take postings.");
            var expected = Kind == PartyKind.Customer ? AccountType.Asset : AccountType.Liability;
            if (account.AccountType != expected)
                throw new AccountingDomainException(Kind == PartyKind.Customer
                    ? "A customer's control account must be an asset (receivables) account."
                    : "A supplier's control account must be a liability (payables) account.");
            ControlAccountId = account.Id;
            ControlAccount = account;
        }

        private static void Check(string? value, int max, string field)
        {
            if (value is not null && value.Trim().Length > max)
                throw new AccountingDomainException($"{field} is limited to {max} characters.");
        }

        private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
