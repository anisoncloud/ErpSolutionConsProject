namespace Erp.Modules.PurchaseInventory.Entities
{
    /// <summary>A business rule was broken. The message is safe to show to the user.</summary>
    public class PiDomainException : Exception
    {
        public PiDomainException(string message) : base(message) { }
    }
}
