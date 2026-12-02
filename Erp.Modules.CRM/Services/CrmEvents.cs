using Erp.Core.Contracts.Crm;
using Erp.Modules.CRM.Entities;
using Erp.Modules.CRM.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Modules.CRM.Services
{
    public interface ICrmEventPublisher
    {
        Task PublishAsync<TEvent>(TEvent integrationEvent) where TEvent : ICrmIntegrationEvent;
    }

    /// <summary>In-process publisher. Runs after the CRM change is saved; a failing handler is logged, never rethrown.</summary>
    public class CrmEventPublisher : ICrmEventPublisher
    {
        private readonly IServiceProvider _services;
        private readonly ILogger<CrmEventPublisher> _log;
        public CrmEventPublisher(IServiceProvider services, ILogger<CrmEventPublisher> log) { _services = services; _log = log; }

        public async Task PublishAsync<TEvent>(TEvent integrationEvent) where TEvent : ICrmIntegrationEvent
        {
            foreach (var handler in _services.GetServices<ICrmIntegrationEventHandler<TEvent>>())
            {
                try { await handler.HandleAsync(integrationEvent); }
                catch (Exception ex)
                {
                    _log.LogError(ex, "CRM event handler {Handler} failed for {Event}", handler.GetType().Name, typeof(TEvent).Name);
                }
            }
        }
    }

    /// <summary>Read-only view of CRM customers for other modules (registered only when CRM is installed).</summary>
    public class CrmCustomerQuery : ICrmCustomerQuery
    {
        private readonly ICrmUnitOfWork _uow;
        public CrmCustomerQuery(ICrmUnitOfWork uow) => _uow = uow;

        private IQueryable<Company> Customers() => _uow.CrmCompanies.Query().AsNoTracking().Where(c => c.IsCustomer && !c.IsDeleted);

        public async Task<CrmCustomerDto?> GetByIdAsync(int companyId, CancellationToken ct)
            => (await Project(Customers().Where(c => c.Id == companyId), ct)).FirstOrDefault();

        public async Task<IReadOnlyList<CrmCustomerDto>> SearchAsync(string? term, int take, CancellationToken ct)
        {
            var q = Customers();
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                q = q.Where(c => c.Name.Contains(t) || (c.CompanyEmail != null && c.CompanyEmail.Contains(t)) || (c.CompanyPhone != null && c.CompanyPhone.Contains(t)));
            }
            return await Project(q.OrderBy(c => c.Name).Take(Math.Clamp(take, 1, 200)), ct);
        }

        public async Task<IReadOnlyList<CrmCustomerDto>> GetByIdsAsync(IEnumerable<int> ids, CancellationToken ct)
        {
            var list = ids.Distinct().ToList();
            return list.Count == 0 ? new List<CrmCustomerDto>() : await Project(Customers().Where(c => list.Contains(c.Id)), ct);
        }

        public Task<IReadOnlyList<CrmCustomerDto>> ListCustomersAsync(CancellationToken ct)
            => Project(Customers().OrderBy(c => c.Name), ct);

        private static async Task<IReadOnlyList<CrmCustomerDto>> Project(IQueryable<Company> q, CancellationToken ct)
        {
            // Primary contact = the first contact added.
            var rows = await q.Select(c => new
            {
                c.Id, c.Name, c.CompanyAddress, c.CompanyPhone, c.CompanyEmail, c.IsActive,
                Contact = c.Contacts!.Where(k => !k.IsDeleted).OrderBy(k => k.Id).Select(k => new { k.Name, k.Phone, k.Email }).FirstOrDefault()
            }).ToListAsync(ct);
            return rows.Select(r => new CrmCustomerDto(r.Id, r.Name, r.CompanyAddress, r.CompanyPhone, r.CompanyEmail, r.IsActive,
                r.Contact?.Name, r.Contact?.Phone, r.Contact?.Email)).ToList();
        }
    }
}
