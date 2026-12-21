namespace Erp.Modules.Construction.Security
{
    /// <summary>Permission names; each is an authorization policy satisfied by a role claim of type <see cref="ClaimType"/>.</summary>
    public static class ConstructionPermissions
    {
        public const string ClaimType = "permission";

        public const string ProjectView = "CON.Project.View";
        /// <summary>Creating and editing projects (which also creates each project's site store).</summary>
        public const string ProjectManage = "CON.Project.Manage";

        /// <summary>Site expenses: labour payments, tips, tea and water, carrying, small items.</summary>
        public const string ExpenseView = "CON.Expense.View";
        public const string ExpenseManage = "CON.Expense.Manage";
        /// <summary>Posting an expense (sends its journal to Accounting) and reversing one.</summary>
        public const string ExpensePost = "CON.Expense.Post";
        /// <summary>The list of expense heads and the Accounting account each goes to.</summary>
        public const string SetupManage = "CON.Setup.Manage";

        /// <summary>Contractors, their work orders, bills and payments.</summary>
        public const string ContractorView = "CON.Contractor.View";
        /// <summary>Contractors and work orders, and draft bills and payments.</summary>
        public const string ContractorManage = "CON.Contractor.Manage";
        /// <summary>Posting bills and payments (sends their journals to Accounting) and reversing them.</summary>
        public const string ContractorPost = "CON.Contractor.Post";

        /// <summary>Monthly salary sheets and staff advances.</summary>
        public const string SalaryView = "CON.Salary.View";
        public const string SalaryManage = "CON.Salary.Manage";
        /// <summary>Posting sheets and advances (sends their journals to Accounting) and reversing them.</summary>
        public const string SalaryPost = "CON.Salary.Post";

        public static readonly IReadOnlyList<string> All = new[]
        {
            ProjectView, ProjectManage, ExpenseView, ExpenseManage, ExpensePost, SetupManage, ContractorView, ContractorManage, ContractorPost,
            SalaryView, SalaryManage, SalaryPost
        };
    }
}
