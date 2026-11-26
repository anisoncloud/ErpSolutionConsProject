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

    public static class AccountingUserContextExtensions
    {
        /// <summary>Throws unless the user holds at least one of the permissions, so the service is safe even if a controller forgets.</summary>
        public static void Require(this IAccountingUserContext user, params string[] anyOf)
        {
            if (!anyOf.Any(user.HasPermission))
                throw new Erp.Modules.Accounting.Entities.AccountingDomainException("You do not have permission to do this.");
        }
    }
}
