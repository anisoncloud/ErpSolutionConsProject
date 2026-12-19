# Erp.Modules.Construction - Progress Log

Construction site accounting: projects (building sites), materials bought and used per site, site expenses, contractors and the
monthly salary sheet. There is no separate spec file; the agreed plan is summarised below. Update this file after every step
(what was done, files/migration names, commit hash once committed), and keep the status table and known gaps current.

## Decisions (agreed 2026-12-19)
- **Several projects at once.** Every purchase, issue, expense, contractor bill and salary sheet carries a project. The project
  code is the **cost center** on voucher lines (`VoucherLine.CostCenter`), so Accounting's reports can already be read per project.
- **Materials go into a site store, then are issued.** Each project gets its own warehouse in Purchase & Inventory
  (`SITE-<project code>`), so bought, used and left over are all known. Stock stays in Purchase & Inventory's one ledger
  (weighted average cost); this module never moves stock itself.
- **Labour:** payment entries only (no attendance or muster roll).
- **Salary:** a simple monthly salary sheet for guards, engineers and staff (HRM employees).
- Modular monolith conventions: module `Erp.Modules.Construction`, schema `con`, MVC Area `Construction`, manual DI in
  `Program.cs`, other modules reached only through `Erp.Core/Contracts` with soft ids.

## Status by slice

| # | Slice | Status |
|---|---|---|
| 1 | Skeleton, project master with site store, seed (units, materials, project cost accounts) | Done (migration `AddConstructionProjects` applied 2026-12-19; seeder not yet run against the database; screens not tried in a browser) |
| 2 | Direct purchase (with or without a supplier, truck count/CFT), in Purchase & Inventory | Not started |
| 3 | Material issue to a project (project and work area on stock issues) | Not started |
| 4 | Site expenses: labour payment, tips, snacks, water, misc; posting settings | Not started |
| 5 | Contractors: work orders, running bills, payments | Not started |
| 6 | Monthly salary sheet, staff advances | Not started |
| 7 | Reports and project dashboard (purchase summary with rates, consumption, balance, supplier dues, cost vs budget) | Not started |
| 8 | Tests and documentation | Started: test project exists (14 tests) |

## Known gaps
- Posting settings (which account each kind of site cost goes to) arrive with slice 4, when the first document posts.
- `IEmployeeLookup` (HRM employees for the salary sheet) arrives with slice 6.
- The seeder adds a "Project Costs" expense group and a "Staff Advances" asset account to the chart, but **no "Contractor
  Payable" account**: a second payable control account would stop Purchase from creating suppliers (SupplierPartyService
  picks the only one). Slice 5 decides how contractors are owed (supplier parties under Accounts Payable, or a plain liability).
- The project form does not send its row version, so two people editing the same project at once: the last save wins.
- A project cannot be deleted (only deactivated or completed). Its site store is not deactivated with it.
- Only `Admin` gets the `CON.*` permissions (through `PermissionCatalog.AdminDefaults`); there is no standard "Site manager" role yet.
- Seeded materials keep one stock unit each (cement in bags, sand and stone in CFT, rod in ton). There is no unit conversion
  (e.g. trucks to CFT, kg to ton); slice 2 records the truck count beside the CFT instead.
- Tests run on the EF in-memory database: no transactions, unique indexes or row versions, and searches are case-sensitive there.

## Change log (newest first)

### 2026-12-19 (slice 1: skeleton, projects with site stores, seed)
- New project `Erp.Modules.Construction` (in `Erp.Solution.slnx`, referenced by Erp.Infrastructure and Erp.Web):
  - `Entities/Project.cs` (code up to 15 characters, fixed after creation; name, address, client, dates, budget, status
    Planning/Running/OnHold/Completed, `WarehouseId` soft link), `Entities/ConstructionDomainException.cs`, `Enums/ConstructionEnums.cs`.
  - `Data/ConstructionConfiguration.cs` (table `con.Project`, unique code and unique store among non-deleted projects),
    `Data/ConstructionModuleExtensions.cs` (`ApplyConstructionModule`, `AddConstructionModule`).
  - `Security/ConstructionPermissions.cs`: `CON.Project.View`, `CON.Project.Manage`.
  - `Repositories/IConstructionUnitOfWork.cs`; `Services/ProjectService.cs` (`IProjectService`: list/search, get, save;
    creating a project creates its store in the same transaction) and `ProjectLookup` (the `IProjectLookup` contract);
    `Services/IConstructionUserContext.cs`.
- Contracts in Erp.Core: `Contracts/Construction/ProjectContracts.cs` (`IProjectLookup`, `ProjectLookupDto`) and
  `Contracts/Inventory/SiteStoreContracts.cs` (`ISiteStoreService`), implemented in Purchase & Inventory by
  `Services/SiteStoreService.cs` (creates or reuses the warehouse `SITE-<code>`, sales may not take it below zero).
- Infrastructure: `UnitOfWork` implements `IConstructionUnitOfWork`; `AppDbContext` applies the module; `PermissionCatalog`
  lists the Construction permissions (so Admin gets them); new `Seed/ConstructionSeeder.cs`, run after the Sales seeder:
  - units BAG, CFT, SFT, RFT, TRUCK, TON, COIL and the usual ones (only the missing ones);
  - once: a "Construction materials" category tree (cement, sand, stone and chips, bricks, rod and steel, electrical,
    plumbing, sanitary, hardware, other) and 20 materials (OPC/PCC cement, sand, stone chips, brick chips, bricks, MS rod
    10/12/16/20 mm, binding wire, wire, switch, socket, bulb, shade, pump, PVC pipe);
  - once the chart has its roots: "Project Costs" expense group (Material Consumed, Labour Wages, Labour Tips and Bakshish,
    Contractor Charges, Site Staff Salary, Site Food and Water, Transport and Carrying, Site Utilities, Miscellaneous Site
    Expenses) and "Staff Advances" under Current Assets.
- Web: `Areas/Construction` with `ProjectController` and views Index (search, status filter), Form, Details (store link,
  cost center); `WebConstructionUserContext`; Program.cs registrations; sidebar group "Construction"; layout module name.
- Migration `AddConstructionProjects` (schema `con`, table `Project`), applied to the local database on 2026-12-19 with
  `dotnet ef database update --project Erp.Infrastructure --startup-project Erp.Web`.
- Tests: new `Erp.Modules.Construction.Tests` (14: project creation with store, code rules, edit keeps code and renames
  store, reuse of an existing store warehouse, permission, lookup, search; seeder idempotence, accounts, materials).
  `Erp.Infrastructure.Tests` permission catalog test now includes Construction. All suites pass (Accounting 242,
  Construction 14, Purchase & Inventory 121, Sales 118, Infrastructure 13).
- Commit `168a745` (branch `construction-module`).
