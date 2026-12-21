using Erp.Infrastructure.Data;
using Erp.Modules.Construction.Entities;
using Erp.Modules.Construction.Security;
using Erp.Modules.Construction.Services;
using Erp.Modules.PurchaseInventory.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace Erp.Modules.Construction.Tests
{
    /// <summary>
    /// The real services and UnitOfWork on EF's in-memory database, one database per test. The in-memory provider has no
    /// transactions, row versions or unique indexes, so rollback and concurrency are not covered here.
    /// </summary>
    public abstract class ServiceTestBase
    {
        protected readonly DbContextOptions<AppDbContext> Options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;

        protected AppDbContext Db() => new(Options);
        protected static TestUser As(string name, params string[] denied) => new(name, denied);

        /// <summary>One unit of work (one context) shared by Construction and the Purchase &amp; Inventory store service, as in a web request.</summary>
        protected ProjectService Projects(TestUser? user = null)
        {
            var uow = new UnitOfWork(Db());
            return new ProjectService(uow, user ?? As("site"), new SiteStoreService(uow));
        }

        protected ProjectLookup Lookup() => new(new UnitOfWork(Db()));

        protected static async Task Refused(Func<Task> action, string? contains = null)
        {
            var ex = await Assert.ThrowsAsync<ConstructionDomainException>(action);
            if (contains is not null) Assert.Contains(contains, ex.Message);
        }
    }

    /// <summary>A user holding every Construction permission except those denied.</summary>
    public class TestUser : IConstructionUserContext
    {
        private readonly HashSet<string> _denied;
        public TestUser(string name, params string[] denied) { UserName = name; _denied = denied.ToHashSet(); }
        public string? UserName { get; }
        public bool HasPermission(string permission) => ConstructionPermissions.All.Contains(permission) && !_denied.Contains(permission);
    }
}
