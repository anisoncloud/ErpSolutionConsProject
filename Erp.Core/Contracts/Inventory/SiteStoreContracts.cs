namespace Erp.Core.Contracts.Inventory
{
    /// <summary>
    /// Site stores for construction projects, implemented by Purchase &amp; Inventory: each project keeps its materials in a
    /// warehouse of its own. Call it <b>inside the caller's transaction</b>; it saves on the shared unit of work but opens no
    /// transaction of its own. Refusals are <see cref="StockRejectedException"/>.
    /// </summary>
    public interface ISiteStoreService
    {
        /// <summary>
        /// Creates the warehouse <paramref name="code"/> and returns its id. If a warehouse with that code exists, it is reused
        /// (and reactivated) instead, so linking a project to an existing store works too.
        /// </summary>
        Task<int> EnsureStoreAsync(string code, string name, string? address, string? by);

        /// <summary>Keeps the store's name and address in step with its project.</summary>
        Task UpdateStoreAsync(int warehouseId, string name, string? address, string? by);
    }
}
