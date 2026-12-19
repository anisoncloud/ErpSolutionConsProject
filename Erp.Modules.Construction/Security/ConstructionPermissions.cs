namespace Erp.Modules.Construction.Security
{
    /// <summary>Permission names; each is an authorization policy satisfied by a role claim of type <see cref="ClaimType"/>.</summary>
    public static class ConstructionPermissions
    {
        public const string ClaimType = "permission";

        public const string ProjectView = "CON.Project.View";
        /// <summary>Creating and editing projects (which also creates each project's site store).</summary>
        public const string ProjectManage = "CON.Project.Manage";

        public static readonly IReadOnlyList<string> All = new[] { ProjectView, ProjectManage };
    }
}
