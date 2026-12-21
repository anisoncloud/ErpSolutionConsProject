# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Stack & commands

.NET 10 / ASP.NET Core MVC (Razor views), EF Core 10 on SQL Server, ASP.NET Identity. Solution file: `Erp.Solution.slnx`. There are no test projects and no lint config.

```
dotnet build Erp.Solution.slnx
dotnet run --project Erp.Web                      # startup project
# EF migrations live in Erp.Infrastructure, startup project is Erp.Web:
dotnet ef migrations add <Name> --project Erp.Infrastructure --startup-project Erp.Web
dotnet ef database update --project Erp.Infrastructure --startup-project Erp.Web
# Docker (SQL Server + web on :8080); requires MSSQL_SA_PASSWORD and MSSQL_DATABASE in .env
docker compose up --build
```

Connection string key is `ErpSolutionConn` (`Erp.Web/appsettings.json`, defaults to a local SQL Express instance; docker-compose overrides via env var). On startup `IdentitySeeder` (Erp.Infrastructure/Seed) seeds default roles/admin, so the DB must be migrated first.

## Architecture

Modular monolith. Dependency direction: `Erp.Web` → `Erp.Infrastructure` → `Erp.Modules.*` → `Erp.Core`.

- **Erp.Core** – shared kernel: `BaseEntity`, Identity entities (`ApplicationUser`/`ApplicationRole`), `IGenericRepository<>`, `IUnitOfWork` (with `ExecuteInTransactionAsync` for multi-repository work), pagination (`GridQueryParameters`, `PagedResult`), file storage, and cross-module contracts (e.g. `Contracts/Crm/ICrmLookupService`) so modules don't reference each other.
- **Erp.Modules.{HRM,CRM,TPM}** – active feature modules, each with Entities, DTOs, ViewModels, MappingDto, Repositories, Services (and HRM: Settings, StaticData). Accounting and Inventory are empty stubs. Modules own their EF configuration (`IEntityTypeConfiguration` classes); e.g. HRM exposes `ApplyHrmModule(ModelBuilder)` and `AddHrmModule(IServiceCollection, IConfiguration)` in `Erp.Modules.HRM/Data/HrmModuleExtensions.cs`, which registers leave services, the clock, and the `LeaveEntitlementBackgroundService` hosted job.
- **Erp.Infrastructure** – the single `AppDbContext` (Identity + all module entities), all migrations, `GenericRepository`, concrete repositories (`Repositories/{CRM,HRM,...}`), the concrete `UnitOfWork`, and seeding. Because it references every module, it is the only place that can see all entities.
- **Erp.Web** – composition root (`Program.cs`) plus MVC. Feature UIs are MVC Areas (`Areas/HRM`, `Areas/CRM`, `Areas/TPM`); the default area route is `{area}/{controller=Employee}/{action=Index}`.

### Unit of work wiring
Each module defines its own UoW interface (`IHrmUnitOfWork`, `ITpmUnitOfWork`, `ICrmUnitOfWork`); all are implemented by the one `Infrastructure.Data.UnitOfWork`, which creates repositories (they are not registered in DI individually). Services take their module's UoW interface. New modules/services must be registered manually in `Erp.Web/Program.cs` (services, UoW interface mapping).

### Adding an entity (typical flow)
Entity + `IEntityTypeConfiguration` in the module → repository interface in module, implementation in `Erp.Infrastructure/Repositories/<Module>` → expose on the module's UoW interface and `UnitOfWork` → service + DTO/mapping → register in `Program.cs` → add migration (see above) → controller/views in `Erp.Web/Areas/<Module>`.

## Notes
- `query/` holds ad-hoc SQL scripts and `ems/` a screenshot; neither is part of the build.
- Names are normalized via `Erp.Core/StaticClasses/NameNormalizer.cs` (see the `NormalizeName` migration).
- `Erp.Application` and `Erp.DataStore` are not in the solution and appear to be unused leftovers.

## Accounting module progress log
The Accounting module is built against `Erp.Modules.Accounting-Development-Prompt.md` (read-only spec). After **every** step of Accounting work (a slice, a feature, a migration, a fix, tests), update `Erp.Modules.Accounting-Progress.md` in the same turn: add a dated entry at the top of the change log (what was done, files/migration names, commit hash once committed) and adjust the status table and known gaps. Do not edit the spec file.

## Sales module progress log
The Sales module (including POS) is built against `Erp.Modules.Sales-Development-Prompt.md` (read-only spec). After **every** step of Sales work (a slice, a feature, a migration, a fix, tests), update `Erp.Modules.Sales-Progress.md` in the same turn: add a dated entry at the top of the change log (what was done, files/migration names, commit hash once committed) and adjust the status table and known gaps. Do not edit the spec file.

## Construction module progress log
The Construction module (projects/sites, site stores, materials per project, site expenses, contractors, salary sheet) has no spec file; its agreed plan and decisions are at the top of `Erp.Modules.Construction-Progress.md`. After **every** step of Construction work, update that file in the same turn: add a dated entry at the top of the change log (what was done, files/migration names, commit hash once committed) and adjust the status table and known gaps. Construction work that changes Purchase & Inventory or Accounting is also recorded in their progress logs.
