using Erp.Core.Contracts.Construction;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Repositories;

namespace Erp.Modules.PurchaseInventory.Services
{
    /// <summary>
    /// The store and the construction project of a document go together: a project's document uses its site store unless another
    /// store is chosen, and a document on a site store always belongs to that store's project. Without Construction (no
    /// <see cref="IProjectLookup"/>) documents have no project.
    /// </summary>
    internal static class ProjectStores
    {
        /// <param name="keepingProject">The saved document already has this project: a project closed since then is still accepted.</param>
        /// <param name="newWhat">What is refused on a closed project, e.g. "purchases".</param>
        public static async Task<(int WarehouseId, int? ProjectId, ProjectLookupDto? Project)> ResolveAsync(IPurchaseInventoryUnitOfWork uow,
            IProjectLookup? projects, int warehouseId, int? projectId, bool keepingProject, string newWhat)
        {
            if (projectId is <= 0) projectId = null;
            ProjectLookupDto? project = null;
            if (projectId is int pid)
            {
                if (projects is null) throw new PiDomainException("Projects are not available.");
                project = await projects.GetAsync(pid) ?? throw new PiDomainException("The project was not found.");
                if (!keepingProject && (!project.IsActive || project.Status == "Completed"))
                    throw new PiDomainException($"Project {project.Code} is closed for new {newWhat}.");
                if (warehouseId <= 0) warehouseId = project.WarehouseId ?? 0;
            }
            if (warehouseId <= 0) throw new PiDomainException("Choose the store.");
            var warehouse = await uow.Warehouses.GetByIdAsync(warehouseId);
            if (warehouse is null || warehouse.IsDeleted || !warehouse.IsActive) throw new PiDomainException("Choose an active store.");

            if (projects is not null && await projects.FindByWarehouseAsync(warehouseId) is { } owner)
            {
                if (project is null)
                {
                    if (!keepingProject && (!owner.IsActive || owner.Status == "Completed"))
                        throw new PiDomainException($"{warehouse.Name} belongs to project {owner.Code}, which is closed for new {newWhat}.");
                    project = owner;
                }
                else if (owner.Id != project.Id)
                    throw new PiDomainException($"{warehouse.Name} is the store of project {owner.Code}, not of {project.Code}.");
            }
            return (warehouseId, project?.Id, project);
        }

        /// <summary>Cost center (project code) by project id, and by site store, for the Accounting entries.</summary>
        public static async Task<(Dictionary<int, string> ByProject, Dictionary<int, string> ByStore)> CodesAsync(IProjectLookup? projects)
        {
            if (projects is null) return (new(), new());
            var all = await projects.ListAsync(openOnly: false);
            return (all.ToDictionary(p => p.Id, p => p.Code),
                    all.Where(p => p.WarehouseId != null).GroupBy(p => p.WarehouseId!.Value).ToDictionary(g => g.Key, g => g.First().Code));
        }
    }
}
