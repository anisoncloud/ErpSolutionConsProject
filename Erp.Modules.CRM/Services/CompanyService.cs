using Erp.Core.Contracts.Crm;
using Erp.Core.Interfaces;
using Erp.Core.Pagination;
using Erp.Core.StaticClasses;
using Erp.Modules.CRM.DTOs;
using Erp.Modules.CRM.Entities;
using Erp.Modules.CRM.MappingDto;
using Erp.Modules.CRM.Repositories;
using System;
using System.Collections.Generic;
using System.Text;

namespace Erp.Modules.CRM.Services
{
    public class CrmCompanyService : ICrmCompanyService
    {
        private readonly ICrmUnitOfWork _uow;
        private readonly ICrmEventPublisher _events;
        public CrmCompanyService(ICrmUnitOfWork uow, ICrmEventPublisher events)
        {
            _uow = uow;
            _events = events;
        }
        public async Task<CompanyDto> CreateCompany(CompanyCreateDto dto)
        {
            if (dto == null)
            {
                throw new ArgumentNullException(nameof(dto));
            }
            if (string.IsNullOrWhiteSpace(dto.Name))
            {
                throw new ArgumentException("Company name can not be empty", nameof(dto.Name));
            }
            string NormalizedName = NameNormalizer.Normalize(dto.Name);
            var isExists = await _uow.CrmCompanies.ExistsAsync(c => c.NormalizedName == NormalizedName);
            if (isExists == true)
            {
                throw new InvalidOperationException(
                   $"A Company with the name {dto.Name.ToUpper()} is already exists!");
            }
            var model = new Company
            {
                Name = dto.Name.Trim(),
                NormalizedName = NormalizedName,
                Description = dto.Description,
                CompanyAddress = dto.CompanyAddress,
                CompanyPhone = dto.CompanyPhone,
                CompanyEmail = dto.CompanyEmail,
                MotherCompanyId = dto.MotherCompanyId == 0 ? null : dto.MotherCompanyId,
                IsCustomer = dto.IsCustomer
            };
            await _uow.CrmCompanies.AddAsync(model);
            await _uow.SaveChangesAsync();
            if (model.IsCustomer)
                await _events.PublishAsync(new CompanyWonIntegrationEvent(model.Id, DateTime.UtcNow));
            return model.ToDto();
        }

        public async Task<CompanyCreateDto?> GetForEditAsync(int id)
        {
            var c = await _uow.CrmCompanies.GetByIdAsync(id);
            return c is null ? null : new CompanyCreateDto(c.Name, c.Description, c.MotherCompanyId ?? 0, c.CompanyEmail, c.CompanyPhone, c.CompanyAddress, c.IsCustomer);
        }

        public async Task UpdateCompany(int id, CompanyCreateDto dto)
        {
            if (dto == null) throw new ArgumentNullException(nameof(dto));
            if (string.IsNullOrWhiteSpace(dto.Name))
                throw new ArgumentException("Company name can not be empty", nameof(dto.Name));
            var model = await _uow.CrmCompanies.GetByIdAsync(id)
                        ?? throw new InvalidOperationException("The company was not found.");
            var normalized = NameNormalizer.Normalize(dto.Name);
            if (await _uow.CrmCompanies.ExistsAsync(c => c.NormalizedName == normalized && c.Id != id))
                throw new InvalidOperationException($"A Company with the name {dto.Name.ToUpper()} is already exists!");

            var wasCustomer = model.IsCustomer;
            model.Name = dto.Name.Trim();
            model.NormalizedName = normalized;
            model.Description = dto.Description;
            model.CompanyAddress = dto.CompanyAddress;
            model.CompanyPhone = dto.CompanyPhone;
            model.CompanyEmail = dto.CompanyEmail;
            model.MotherCompanyId = dto.MotherCompanyId == 0 ? null : dto.MotherCompanyId;
            model.IsCustomer = dto.IsCustomer;
            await _uow.CrmCompanies.UpdateAsync(model);
            await _uow.SaveChangesAsync();

            if (model.IsCustomer && !wasCustomer)
                await _events.PublishAsync(new CompanyWonIntegrationEvent(model.Id, DateTime.UtcNow));
            else if (model.IsCustomer)
                await _events.PublishAsync(new CompanyUpdatedIntegrationEvent(model.Id, model.Name, model.CompanyAddress, model.CompanyPhone,
                    model.CompanyEmail, model.IsActive, null, null, null, DateTime.UtcNow));
        }

        public async Task<IEnumerable<CompanyDto>> GetAllCompanys()
        {
            var model = await _uow.CrmCompanies.GetAllAsync(x=>x.OrderBy(x=>x.Name));
            return model.ToListDto();
        }

        public async Task<PagedResult<CompanyListItemDto>> GetAllCompanyListAsync(GridQueryParameters parameters)
        {
            var paged = await _uow.CrmCompanies.GetAllCompaniesPagedAsync(parameters);

            // Service's job: map to DTO / apply business rules.
            // NOT the place to re-implement sorting/paging — that already
            // happened in SQL, in the repository.
            return new PagedResult<CompanyListItemDto>
            {
                Items = paged.Items.Select(e => new CompanyListItemDto
                {
                    Id = e.Id,
                    Name = e.Name,
                    CompanyEmail = e.CompanyEmail,
                    CompanyPhone = e.CompanyPhone,
                    NormalizedName = e.NormalizedName
                }).ToList(),
                TotalCount = paged.TotalCount,
                PageNumber = paged.PageNumber,
                PageSize = paged.PageSize,
                SearchTerm = paged.SearchTerm,
                SortColumn = paged.SortColumn,
                SortDirection = paged.SortDirection
            };
        }

        public async Task<IEnumerable<CompanyDto>> GetCompaniesWithContactsAsync()
        {
            var dto = await _uow.CrmCompanies.GetCompaniesWithContactsAsync();
            return dto.ToDtoListWithContacts();
        }

    }
}
