namespace Erp.Core.Contracts.Construction
{
    /// <summary>
    /// A construction project (building site) as other modules see it. <see cref="Code"/> is also the cost center written on
    /// voucher lines. <see cref="WarehouseId"/> is the project's site store in Purchase &amp; Inventory.
    /// </summary>
    public record ProjectLookupDto(int Id, string Code, string Name, int? WarehouseId, string Status, bool IsActive);

    /// <summary>Read-only view of construction projects, implemented by the Construction module.</summary>
    public interface IProjectLookup
    {
        /// <summary>Projects for a dropdown, newest code last. <paramref name="openOnly"/>: active and not completed.</summary>
        Task<IReadOnlyList<ProjectLookupDto>> ListAsync(bool openOnly = true);
        Task<ProjectLookupDto?> GetAsync(int id);
        /// <summary>The project whose site store is this warehouse, or null when the warehouse is not a site store.</summary>
        Task<ProjectLookupDto?> FindByWarehouseAsync(int warehouseId);
    }
}
