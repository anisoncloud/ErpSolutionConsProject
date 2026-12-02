namespace Erp.Modules.PurchaseInventory.Services
{
    /// <summary>Who is acting. Implemented in Erp.Web over HttpContext.</summary>
    public interface IPurchaseInventoryUserContext
    {
        string? UserName { get; }
        bool HasPermission(string permission);
    }
}
