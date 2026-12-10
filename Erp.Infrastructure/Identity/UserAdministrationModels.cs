namespace Erp.Infrastructure.Identity
{
    /// <summary>Who is acting: the signed-in administrator.</summary>
    public record ActorInfo(Guid Id, string Name, string? Ip);

    /// <summary>A refused change, with a message for the screen.</summary>
    public class UserAdminException : Exception
    {
        public UserAdminException(string message) : base(message) { }
    }

    public static class UserStatus
    {
        public const string Active = "Active";
        public const string Disabled = "Disabled";
        public const string Locked = "Locked";
        public const string EmployeeInactive = "EmployeeInactive";
        public const string MustChangePassword = "MustChangePassword";
    }

    public class UserListItem
    {
        public Guid Id { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string? EmployeeCode { get; set; }
        public List<string> Roles { get; set; } = new();
        public bool IsActive { get; set; }
        public bool IsLocked { get; set; }
        /// <summary>Null: no employee is linked.</summary>
        public bool? EmployeeActive { get; set; }
        public bool MustChangePassword { get; set; }
        public DateTime? LastSignInAt { get; set; }
        /// <summary>Whether this user can sign in now.</summary>
        public bool CanSignIn => IsActive && !IsLocked && EmployeeActive != false;
    }

    public class EmployeeLink
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string? Department { get; set; }
        public string? Designation { get; set; }
        public bool IsActive { get; set; }
    }

    public class UserDetails : UserListItem
    {
        public EmployeeLink? Employee { get; set; }
        public DateTimeOffset? LockoutEnd { get; set; }
        public int FailedAttempts { get; set; }
        public DateTime CreatedAt { get; set; }
        public string? CreatedBy { get; set; }
        /// <summary>Permission names the user holds through all their roles.</summary>
        public List<string> Permissions { get; set; } = new();
        /// <summary>Separation-of-duties warnings for those permissions (none listed for Admin, which holds everything by design).</summary>
        public List<string> Conflicts { get; set; } = new();
    }

    public class RoleListItem
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public bool IsSystem { get; set; }
        public bool IsStandard { get; set; }
        public int UserCount { get; set; }
        public int PermissionCount { get; set; }
    }

    public class RoleDetails : RoleListItem
    {
        public List<string> Permissions { get; set; } = new();
        public List<string> Conflicts { get; set; } = new();
    }

    /// <summary>What a create or a password reset did; the password is shown to the administrator once.</summary>
    public record PasswordResult(Guid UserId, string Password);
}
