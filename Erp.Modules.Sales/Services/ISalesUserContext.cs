namespace Erp.Modules.Sales.Services
{
    /// <summary>Who is acting. Implemented in Erp.Web over HttpContext.</summary>
    public interface ISalesUserContext
    {
        string? UserName { get; }
        bool HasPermission(string permission);
    }
}
