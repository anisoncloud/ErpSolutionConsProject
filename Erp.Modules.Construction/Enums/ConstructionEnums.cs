namespace Erp.Modules.Construction.Enums
{
    public enum ProjectStatus
    {
        Planning = 0,
        Running = 1,
        OnHold = 2,
        Completed = 3
    }

    /// <summary>Posting sends the draft journal to Accounting.</summary>
    public enum SiteExpenseStatus { Draft = 1, Posted = 2, Cancelled = 3, Reversed = 4 }
}
