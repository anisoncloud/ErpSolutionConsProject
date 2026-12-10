namespace Erp.Core.Security
{
    /// <summary>
    /// Permissions of the Administration area (users, roles, security log). Like the module permissions, each one is an
    /// authorization policy satisfied by a role claim of type <see cref="ClaimType"/> whose value is the permission name.
    /// </summary>
    public static class AdminPermissions
    {
        public const string ClaimType = "permission";

        public const string UserView = "Admin.User.View";
        /// <summary>Create users, assign roles, disable, unlock, reset passwords.</summary>
        public const string UserManage = "Admin.User.Manage";
        /// <summary>Create roles and choose their permissions.</summary>
        public const string RoleManage = "Admin.Role.Manage";
        public const string AuditView = "Admin.Audit.View";

        public static readonly IReadOnlyList<string> All = new[] { UserView, UserManage, RoleManage, AuditView };
    }
}
