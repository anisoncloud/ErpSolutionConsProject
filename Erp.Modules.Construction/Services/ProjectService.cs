using Erp.Core.Contracts.Construction;
using Erp.Core.Contracts.Inventory;
using Erp.Modules.Construction.DTOs;
using Erp.Modules.Construction.Entities;
using Erp.Modules.Construction.Enums;
using Erp.Modules.Construction.Repositories;
using Erp.Modules.Construction.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Construction.Services
{
    public interface IProjectService
    {
        Task<List<ProjectListItemDto>> ListAsync(string? search = null, ProjectStatus? status = null, bool includeInactive = false);
        Task<ProjectFormDto?> GetAsync(int id);
        /// <summary>Creates (with its site store) or updates a project and returns its id.</summary>
        Task<int> SaveAsync(ProjectFormDto dto);
    }

    public class ProjectService : IProjectService
    {
        private readonly IConstructionUnitOfWork _uow;
        private readonly IConstructionUserContext _user;
        private readonly ISiteStoreService _stores;

        public ProjectService(IConstructionUnitOfWork uow, IConstructionUserContext user, ISiteStoreService stores)
        {
            _uow = uow;
            _user = user;
            _stores = stores;
        }

        public async Task<List<ProjectListItemDto>> ListAsync(string? search = null, ProjectStatus? status = null, bool includeInactive = false)
        {
            var q = _uow.Projects.Query().AsNoTracking().Where(p => !p.IsDeleted);
            if (!includeInactive) q = q.Where(p => p.IsActive);
            if (status is { } s) q = q.Where(p => p.Status == s);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                q = q.Where(p => p.Code.Contains(term) || p.Name.Contains(term) || (p.ClientName != null && p.ClientName.Contains(term))
                                 || (p.Address != null && p.Address.Contains(term)));
            }
            return await q.OrderBy(p => p.Status == ProjectStatus.Completed).ThenBy(p => p.Code)
                .Select(p => new ProjectListItemDto
                {
                    Id = p.Id, Code = p.Code, Name = p.Name, Address = p.Address, ClientName = p.ClientName, StartDate = p.StartDate,
                    ExpectedEndDate = p.ExpectedEndDate, Budget = p.Budget, Status = p.Status, IsActive = p.IsActive, WarehouseId = p.WarehouseId
                }).ToListAsync();
        }

        public async Task<ProjectFormDto?> GetAsync(int id)
        {
            var p = await _uow.Projects.Query().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            return p is null ? null : new ProjectFormDto
            {
                Id = p.Id, Code = p.Code, Name = p.Name, Address = p.Address, ClientName = p.ClientName, StartDate = p.StartDate,
                ExpectedEndDate = p.ExpectedEndDate, Budget = p.Budget, Status = p.Status, IsActive = p.IsActive, Notes = p.Notes,
                WarehouseId = p.WarehouseId
            };
        }

        public async Task<int> SaveAsync(ProjectFormDto dto)
        {
            if (!_user.HasPermission(ConstructionPermissions.ProjectManage)) throw new ConstructionDomainException("You do not have permission to do this.");
            var by = _user.UserName;
            try
            {
                return await _uow.ExecuteInTransactionAsync(async () =>
                {
                    Project project;
                    if (dto.Id == 0)
                    {
                        var code = Project.CleanCode(dto.Code);
                        if (await _uow.Projects.ExistsAsync(p => p.Code == code && !p.IsDeleted))
                            throw new ConstructionDomainException($"A project with the code {code} already exists.");
                        project = Project.Create(code, dto.Name, dto.Address, dto.ClientName, dto.StartDate, dto.ExpectedEndDate, dto.Budget, dto.Notes, by);
                        project.SetStatus(dto.Status, by);
                        project.SetActive(dto.IsActive, by);
                        await _uow.Projects.AddAsync(project);
                        await _uow.SaveChangesAsync();

                        var storeCode = Project.StorePrefix + project.Code;
                        var storeId = await _stores.EnsureStoreAsync(storeCode, StoreName(project), project.Address, by);
                        if (await _uow.Projects.ExistsAsync(p => p.WarehouseId == storeId && p.Id != project.Id && !p.IsDeleted))
                            throw new ConstructionDomainException($"The warehouse {storeCode} is already the store of another project.");
                        project.LinkStore(storeId, by);
                    }
                    else
                    {
                        project = await _uow.Projects.Query().FirstOrDefaultAsync(p => p.Id == dto.Id && !p.IsDeleted)
                                  ?? throw new ConstructionDomainException("The project was not found.");
                        project.Update(dto.Name, dto.Address, dto.ClientName, dto.StartDate, dto.ExpectedEndDate, dto.Budget, dto.Notes, by);
                        project.SetStatus(dto.Status, by);
                        project.SetActive(dto.IsActive, by);
                        if (project.WarehouseId is int w) await _stores.UpdateStoreAsync(w, StoreName(project), project.Address, by);
                    }
                    await _uow.SaveChangesAsync();
                    return project.Id;
                });
            }
            catch (StockRejectedException ex) { throw new ConstructionDomainException(ex.Message); }
            catch (DbUpdateConcurrencyException) { throw new ConstructionDomainException("Someone else changed this project. Open it again and repeat your change."); }
        }

        private static string StoreName(Project p) => $"Site store - {p.Name}";
    }

    /// <summary>The <see cref="IProjectLookup"/> contract for other modules.</summary>
    public class ProjectLookup : IProjectLookup
    {
        private readonly IConstructionUnitOfWork _uow;
        public ProjectLookup(IConstructionUnitOfWork uow) => _uow = uow;

        public async Task<IReadOnlyList<ProjectLookupDto>> ListAsync(bool openOnly = true)
        {
            var q = _uow.Projects.Query().AsNoTracking().Where(p => !p.IsDeleted);
            if (openOnly) q = q.Where(p => p.IsActive && p.Status != ProjectStatus.Completed);
            var rows = await q.OrderBy(p => p.Code).ToListAsync();
            return rows.Select(Map).ToList();
        }

        public async Task<ProjectLookupDto?> GetAsync(int id)
        {
            var p = await _uow.Projects.Query().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            return p is null ? null : Map(p);
        }

        public async Task<ProjectLookupDto?> FindByWarehouseAsync(int warehouseId)
        {
            var p = await _uow.Projects.Query().AsNoTracking().FirstOrDefaultAsync(x => x.WarehouseId == warehouseId && !x.IsDeleted);
            return p is null ? null : Map(p);
        }

        private static ProjectLookupDto Map(Project p) => new(p.Id, p.Code, p.Name, p.WarehouseId, p.Status.ToString(), p.IsActive);
    }
}
