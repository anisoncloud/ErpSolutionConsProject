using Microsoft.AspNetCore.Identity;
using System;
using System.Collections.Generic;
using System.Text;

namespace Erp.Core.Identity
{
    public class ApplicationRole : IdentityRole<Guid>
    {
        public string? Description { get; set; }
        /// <summary>A built-in role that cannot be renamed or deleted (Admin, whose permissions are also fixed: all of them).</summary>
        public bool IsSystem { get; set; }
    }
}
