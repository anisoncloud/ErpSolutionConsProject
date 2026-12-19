namespace Erp.Modules.Construction.Services
{
    /// <summary>Who is acting. Implemented in Erp.Web over HttpContext.</summary>
    public interface IConstructionUserContext
    {
        string? UserName { get; }
        bool HasPermission(string permission);
    }
}
