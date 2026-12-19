using Erp.Core.Interfaces;
using Erp.Modules.Construction.Entities;

namespace Erp.Modules.Construction.Repositories
{
    public interface IConstructionUnitOfWork : IUnitOfWork
    {
        IGenericRepository<Project> Projects { get; }
    }
}
