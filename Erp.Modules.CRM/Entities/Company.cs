using Erp.Core;
using System;
using System.Collections.Generic;
using System.Text;

namespace Erp.Modules.CRM.Entities
{
    public class Company : BaseEntity
    {
        public string Name { get; set; } = string.Empty;
        public string NormalizedName { get; set; } = string.Empty;
        public int? MotherCompanyId {  get; set; }
        public MotherCompany? MotherCompany { get; set; }
        public string? Description { get; set; }
        public string? CompanyEmail { get; set; }
        public string? CompanyPhone { get; set; }
        public string? CompanyAddress { get; set; }
        /// <summary>True once the company is a customer. Other modules (Accounting) create their customer records from this.</summary>
        public bool IsCustomer { get; set; }
        public ICollection<Domains>? Domains { get; set; }
        public ICollection<Contact>? Contacts { get; set; }
        public ICollection<Hosting>? Hostings { get; set; }
    }
}
