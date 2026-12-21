using Erp.Core.Contracts.Construction;

namespace Erp.Modules.PurchaseInventory.Tests.Services
{
    /// <summary>Construction projects as Purchase &amp; Inventory sees them.</summary>
    public class FakeProjects : IProjectLookup
    {
        private readonly List<ProjectLookupDto> _all = new();
        public void Add(ProjectLookupDto p) => _all.Add(p);
        public Task<IReadOnlyList<ProjectLookupDto>> ListAsync(bool openOnly = true) =>
            Task.FromResult<IReadOnlyList<ProjectLookupDto>>(_all.Where(p => !openOnly || (p.IsActive && p.Status != "Completed")).ToList());
        public Task<ProjectLookupDto?> GetAsync(int id) => Task.FromResult(_all.FirstOrDefault(p => p.Id == id));
        public Task<ProjectLookupDto?> FindByWarehouseAsync(int warehouseId) => Task.FromResult(_all.FirstOrDefault(p => p.WarehouseId == warehouseId));
    }
}
