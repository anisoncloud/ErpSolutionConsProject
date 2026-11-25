namespace Erp.Modules.Accounting.Entities
{
    /// <summary>Raised when an accounting business rule is violated. Message is safe to show to users.</summary>
    public class AccountingDomainException : Exception
    {
        public AccountingDomainException(string message) : base(message) { }
    }
}
