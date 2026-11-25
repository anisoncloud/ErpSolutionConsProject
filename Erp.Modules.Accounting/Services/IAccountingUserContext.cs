namespace Erp.Modules.Accounting.Services
{
    /// <summary>Who is acting, for which company, and what they may do. Implemented in Erp.Web over HttpContext.</summary>
    public interface IAccountingUserContext
    {
        Guid? UserId { get; }
        string? UserName { get; }
        /// <summary>Null means the single default company (multi-company is designed in but not enforced yet).</summary>
        int? CompanyId { get; }
        string? IpAddress { get; }
        string CorrelationId { get; }
        bool HasPermission(string permission);
    }
}
