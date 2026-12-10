using Microsoft.AspNetCore.Identity;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

namespace Erp.Core.Identity
{
    public class ApplicationUser : IdentityUser<Guid>
    {
        public string FullName { get; set; } = string.Empty;
        public string EmployeeCode { get ; set; } = string.Empty;
        public int? DepartmentId { get; set; }      // link to HRM module
        public int? CompanyId {  get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public string? CreatedBy { get; set;  }
        public DateTime? UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }
        public bool IsDeleted { get; set; } = false;
        /// <summary>Set when an administrator gives a temporary password; the user must choose their own before using the app.</summary>
        public bool MustChangePassword { get; set; }
        public DateTime? LastSignInAt { get; set; }
    }
}
