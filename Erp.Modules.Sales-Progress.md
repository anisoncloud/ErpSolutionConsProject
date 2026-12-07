# Erp.Modules.Sales - Progress Log

Built against `Erp.Modules.Sales-Development-Prompt.md` (read-only spec). After every step (a slice, a feature, a migration, a fix, tests), update this file in the same turn: add a dated entry at the top of the change log (what was done, files/migration names, commit hash once committed) and adjust the status table and known gaps. Do not edit the spec file.

## Status by slice

| # | Slice | Status |
|---|---|---|
| 1 | Skeleton, permissions, settings | Done (migration `AddSalesModule` not yet applied; screens not tried in a browser) |
| 2 | Customer directory, CRM link, promotion to Accounting customer | Not started |
| 3 | Item type, selling price, VAT code/inclusive flag, customer service prices, VAT calculator, stock contract (negative stock) | Not started |
| 4 | Quotations and sales orders | Not started |
| 5 | Deliveries, invoices, receipts, Accounting posting, negative-stock cost correction | Not started |
| 6 | Returns and credit notes | Not started |
| 7 | POS foundation: terminals, sessions, versioned API, master-data download, client sale id, customer quick-add | Not started |
| 8 | POS sale screen, payments, receipt, X/Z reports, session posting | Not started |
| 9 | Tests, README, offline design note | Not started |

## Known gaps
- Offline POS (local storage and sync) is deliberately not built; the online POS follows the offline-ready rules in spec section 5.
- Open in the plan: how sales issues get around PI's "no stock leaving before the latest movement" rule (spec section 4).
- Walk-in customer: not in slice 1 (the spec lists it under settings) because there is no customer table yet; it is seeded with the customer directory in slice 2.
- Settings hold no inventory account on purpose: the inventory side of cost of goods sold will come from Purchase & Inventory's posting settings through the stock contract (slice 5), so the two modules cannot disagree.
- Roles: only `Admin` receives the `Sales.*` / `POS.*` permissions (all but `Sales.Approval.Self`). Other roles must be granted by hand.
- `SalesAccountingGateway` (the real Accounting side) has no test of its own yet; the settings tests use a fake gateway.

## Change log (newest first)

### 2026-12-07 (slice 1: skeleton, permissions, settings)
- New project `Erp.Modules.Sales` (same layout as PurchaseInventory), added to `Erp.Solution.slnx`, referenced by Erp.Infrastructure and Erp.Web. Schema `sales`.
- Entities (`Entities/Settings.cs`): `SalesSettings` (one row: goods income, service income, cost of goods sold, optional sales discount, cash over/short accounts, default VAT code; `Validate()` keeps cost of sales off the income accounts and cash over/short on its own) and `SalesSequence` (`sales.Sequence`, unique key+year, row version). `SalesDomainException`.
- `ISalesUnitOfWork` (SalesSettings, SalesSequences), implemented by `Infrastructure.Data.UnitOfWork`; `ApplySalesModule` in `AppDbContext`; `AddSalesModule` registers one policy per permission.
- `SalesPermissions`: the `Sales.*` and `POS.*` permissions from the spec; `AdminDefaults` leaves out `Sales.Approval.Self`. `Erp.Infrastructure/Seed/SalesSeeder.cs` grants them to Admin at startup.
- `Services/DocumentNumbers.cs` (Sales copy of PI's numbering on `sales.Sequence`), `ISalesUserContext` (`Erp.Web/Services/WebSalesUserContext.cs`), `SalesSettingsService` (get, list accounts and VAT codes, save; save needs `Sales.Posting.Manage`, checks every account and the VAT code against Accounting).
- Accounting contract `Erp.Core/Contracts/Accounting/SalesAccountingContracts.cs`: `ISalesAccountingGateway` (postable ordinary accounts; active output VAT codes with a ledger account), `SalesTaxCodeDto`. Implemented by `Erp.Modules.Accounting/Services/SalesAccountingGateway.cs`.
- Web: Area `Sales` with `DashboardController` and `SettingsController` (`Sales.Posting.Manage`), views Dashboard/Index and Settings/Index; "Sales" link in the main menu. All registrations in `Program.cs`.
- Migration `20261207064005_AddSalesModule` (creates `sales.Settings`, `sales.Sequence`; nothing else in the diff). **Not yet applied.**
- Tests: new project `Erp.Modules.Sales.Tests` (`SettingsTests.cs`, 12 tests: save/update, optional discount, permission, required accounts, VAT code required and must be output VAT, unknown account, no Accounting, numbering, permissions). Solution builds; 12 Sales, 106 PI and 238 Accounting tests pass. Commit `5aebec6` (branch `sales-pos-spec`).

### 2026-12-07 (spec written)
- Agreed decisions recorded in `Erp.Modules.Sales-Development-Prompt.md`: one Sales module with POS inside; sales customer directory fed from CRM Company or direct/POS entry; one selling price per product; service items only at customer-specific prices (no fallback, no typed price); VAT code and `PriceIncludesVat` per product/price, POS inclusive and back office exclusive, per-line automatic VAT with invoice-level custom override; negative stock allowed for POS and deliveries; POS online now but offline-ready. No code yet.
- Same step: a "Sales module progress log" rule added to `CLAUDE.md`. Commit `e4058b7` (branch `sales-pos-spec`, from `purchase-inventory-stock`).
