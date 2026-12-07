namespace Erp.Modules.Sales.Entities
{
    /// <summary>A business rule was broken. The message is safe to show to the user.</summary>
    public class SalesDomainException : Exception
    {
        public SalesDomainException(string message) : base(message) { }
    }
}
