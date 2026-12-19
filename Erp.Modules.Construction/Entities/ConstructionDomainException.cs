namespace Erp.Modules.Construction.Entities
{
    /// <summary>A business rule was broken. The message is safe to show to the user.</summary>
    public class ConstructionDomainException : Exception
    {
        public ConstructionDomainException(string message) : base(message) { }
    }
}
