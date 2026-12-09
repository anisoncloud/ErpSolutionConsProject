using Erp.Core;

namespace Erp.Modules.PurchaseInventory.Entities
{
    public record SupplierContactInput(string Name, string? Designation, string? Phone, string? Email, bool IsPrimary);

    /// <summary>
    /// An entry of the supplier directory. It starts as a <b>prospect</b>: it can be invited to RFQs, linked to products and put on
    /// draft orders. It becomes a <b>supplier</b> when the first purchase order to it is approved: Accounting then gets a supplier
    /// party for it, and <see cref="AccountingPartyId"/> links the two (a soft link, no foreign key across modules).
    /// Documents in this module keep the directory id; the party id is used only when talking to Accounting.
    /// </summary>
    public class Supplier : BaseEntity
    {
        private readonly List<SupplierContact> _contacts = new();

        public string Code { get; private set; } = string.Empty;
        public string Name { get; private set; } = string.Empty;
        public string? Address { get; private set; }
        public string? Phone { get; private set; }
        public string? Email { get; private set; }
        public string? Website { get; private set; }
        public string? Tin { get; private set; }
        public string? Bin { get; private set; }
        public int PaymentTermsDays { get; private set; }
        public string? Notes { get; private set; }
        public int? AccountingPartyId { get; private set; }
        public DateTime? BecameSupplierAt { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();
        public IReadOnlyCollection<SupplierContact> Contacts => _contacts;

        public bool IsProspect => AccountingPartyId is null;
        public SupplierContact? PrimaryContact => _contacts.Where(c => !c.IsDeleted).OrderByDescending(c => c.IsPrimary).ThenBy(c => c.Id).FirstOrDefault();

        private Supplier() { }

        public static Supplier Create(string code, string name, string? by)
        {
            var s = new Supplier { CreatedBy = by };
            s.SetIdentity(code, name);
            return s;
        }

        public void SetDetails(string code, string name, string? address, string? phone, string? email, string? website, string? tin, string? bin,
            int paymentTermsDays, string? notes, string? by)
        {
            SetIdentity(code, name);
            Check(address, 300, "Address"); Check(phone, 30, "Phone"); Check(email, 100, "Email"); Check(website, 150, "Website");
            Check(tin, 30, "TIN"); Check(bin, 30, "BIN"); Check(notes, 1000, "Notes");
            if (paymentTermsDays is < 0 or > 365) throw new PiDomainException("Payment terms must be between 0 and 365 days.");
            Address = Clean(address); Phone = Clean(phone); Email = Clean(email); Website = Clean(website);
            Tin = Clean(tin); Bin = Clean(bin); Notes = Clean(notes);
            PaymentTermsDays = paymentTermsDays;
            Touch(by);
        }

        /// <summary>Replaces the contact list. At most one primary; if none is marked, the first one is.</summary>
        public void SetContacts(IReadOnlyList<SupplierContactInput> contacts, string? by)
        {
            var list = contacts.Where(c => !string.IsNullOrWhiteSpace(c.Name)).ToList();
            if (list.Count(c => c.IsPrimary) > 1) throw new PiDomainException("Only one contact can be the primary contact.");
            foreach (var c in list)
            {
                if (c.Name.Trim().Length > 100) throw new PiDomainException("A contact name is limited to 100 characters.");
                Check(c.Designation, 100, "Designation"); Check(c.Phone, 30, "Contact phone"); Check(c.Email, 100, "Contact email");
            }
            var primaryIndex = list.FindIndex(c => c.IsPrimary);
            if (primaryIndex < 0 && list.Count > 0) primaryIndex = 0;

            _contacts.Clear();
            for (var i = 0; i < list.Count; i++)
            {
                var c = list[i];
                _contacts.Add(new SupplierContact
                {
                    Name = c.Name.Trim(), Designation = Clean(c.Designation), Phone = Clean(c.Phone), Email = Clean(c.Email),
                    IsPrimary = i == primaryIndex, CreatedBy = by
                });
            }
            Touch(by);
        }

        /// <summary>Records that Accounting knows this supplier. Idempotent for the same party; another party is refused.</summary>
        public void MarkSupplier(int accountingPartyId, DateTime at, string? by)
        {
            if (accountingPartyId <= 0) throw new PiDomainException("The Accounting supplier is not valid.");
            if (AccountingPartyId == accountingPartyId) return;
            if (AccountingPartyId is not null) throw new PiDomainException("This supplier is already linked to another Accounting supplier.");
            AccountingPartyId = accountingPartyId;
            BecameSupplierAt = at;
            Touch(by);
        }

        public void SetActive(bool active, string? by)
        {
            IsActive = active;
            Touch(by);
        }

        private void Touch(string? by)
        {
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }

        private void SetIdentity(string code, string name)
        {
            if (string.IsNullOrWhiteSpace(code) || code.Trim().Length > 20)
                throw new PiDomainException("The supplier code is required (up to 20 characters).");
            if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 150)
                throw new PiDomainException("The supplier name is required (up to 150 characters).");
            Code = code.Trim().ToUpperInvariant();
            Name = name.Trim();
        }

        private static void Check(string? value, int max, string field)
        {
            if (value is not null && value.Trim().Length > max) throw new PiDomainException($"{field} is limited to {max} characters.");
        }

        private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>A person to talk to at a supplier.</summary>
    public class SupplierContact : BaseEntity
    {
        public int SupplierId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Designation { get; set; }
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public bool IsPrimary { get; set; }
    }
}
