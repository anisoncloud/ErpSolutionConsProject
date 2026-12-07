# Erp.Modules.Sales - Progress Log

Built against `Erp.Modules.Sales-Development-Prompt.md` (read-only spec). After every step (a slice, a feature, a migration, a fix, tests), update this file in the same turn: add a dated entry at the top of the change log (what was done, files/migration names, commit hash once committed) and adjust the status table and known gaps. Do not edit the spec file.

## Status by slice

| # | Slice | Status |
|---|---|---|
| 1 | Skeleton, permissions, settings | Done (migration `AddSalesModule` not yet applied; screens not tried in a browser) |
| 2 | Customer directory, CRM link, promotion to Accounting customer | Done (migration `AddSalesCustomerDirectory` not yet applied; screens not tried in a browser) |
| 3 | Item type, selling price, VAT code/inclusive flag, customer service prices, VAT calculator (stock contract moved to slice 5) | Done (migration `AddSalesPricing` not yet applied; screens not tried in a browser) |
| 4 | Quotations and sales orders | Not started |
| 5 | Stock contract with negative stock, deliveries, invoices, receipts, Accounting posting, negative-stock cost correction | Not started |
| 6 | Returns and credit notes | Not started |
| 7 | POS foundation: terminals, sessions, versioned API, master-data download, client sale id, customer quick-add | Not started |
| 8 | POS sale screen, payments, receipt, X/Z reports, session posting | Not started |
| 9 | Tests, README, offline design note | Not started |

## Known gaps
- Offline POS (local storage and sync) is deliberately not built; the online POS follows the offline-ready rules in spec section 5.
- Open in the plan: how sales issues get around PI's "no stock leaving before the latest movement" rule (spec section 4).
- Customer directory: nothing promotes a prospect yet. `CustomerPromotion.EnsureAsync` is ready and tested, and is called by confirmed orders (slice 4), credit invoices (slice 5) and POS credit sales (slice 8).
- Customer directory: CRM changes to a company (name, contact) are not copied to the directory entry after it is added (Accounting's party does get them through its own CRM handler). A deleted Accounting party leaves the directory entry pointing at it (same as suppliers). No name matching against hand-made Accounting customers (import them first, or a second party is created). Contacts are replaced as a whole on save (2 spare rows on the form). Balance, prices and documents on the details screen come with later slices. No merge tool for duplicate customers yet (planned with offline POS).
- POS quick-add is not built yet (slice 7); `Customer.Create` already takes a client-made `ClientId` and `FindByPhoneAsync` is the duplicate check it will use.
- Settings hold no inventory account on purpose: the inventory side of cost of goods sold will come from Purchase & Inventory's posting settings through the stock contract (slice 5), so the two modules cannot disagree.
- Roles: only `Admin` receives the `Sales.*` / `POS.*` permissions (all but `Sales.Approval.Self`). Other roles must be granted by hand.
- `SalesAccountingGateway` (the real Accounting side) has no test of its own yet; the settings and pricing tests use a fake gateway.
- Pricing: one selling price per product (no price lists, no quantity breaks, no promotions). Customer prices are for services only. Product price changes apply at once (no future-dated product price); customer prices can start on a future date. Ending or replacing a price needs `Sales.Price.Manage`; no approval of price changes. Nothing yet uses `PricingService.PriceAsync` or `VatCalculator` on a document (slices 4, 5, 8).
- VAT: a typed VAT amount (custom VAT) keeps every line's net and changes the total, also for VAT-inclusive lines. The rate comes from Accounting's tax code as it is today; a document will store the rate it used.
- `IProductCatalogQuery.ListChangedSinceAsync` loads all matching products and sorts in memory (fine for a back-office catalog; revisit for POS sync in slice 7).

## Change log (newest first)

### 2026-12-07 (slice 3: selling prices, service prices, VAT calculator)
- **Scope change:** the stock contract with negative stock moved to slice 5. Allowing a sale to take stock below zero changes how Purchase & Inventory values the next receipt (the cost correction), which only makes sense built and tested together with deliveries.
- Purchase & Inventory product (`Entities/Catalog.cs`): `IsService` (a service is never stocked), `PriceIncludesVat` (for `SalePrice`), `SalesVatCodeId` (output VAT code; null = Sales default). `ProductCatalogService` takes an optional `ISalesAccountingGateway`, checks the VAT code, refuses a stocked service and writes a price-history row when the VAT-inclusive flag changes. Product form/details/list show the new fields. The migration marks existing non-stocked products as services (the screen already called them "Service (not stocked)").
- Contract `Erp.Core/Contracts/Inventory/ProductCatalogContracts.cs`: `IProductCatalogQuery` (get, get by ids, barcode, search by kind, changed since) and `CatalogItemDto` / `CatalogItemKind` (Stock, NonStock, Service). Implemented by `Erp.Modules.PurchaseInventory/Services/ProductCatalogQuery.cs`.
- Sales `CustomerPrice` (`Entities/Pricing.cs`, table `sales.CustomerPrice`): price agreed with a customer for a service, VAT-inclusive flag, optional VAT code, `ValidFrom`/`ValidTo` timeline (a new price ends the previous one the day before; same start date corrects; an earlier start is refused).
- `PricingService` (`IPricingService`): list/set/end customer prices (`Sales.Price.Manage`, services of named customers only), and `PriceAsync(customer, product, date)` → `LinePrice` (goods: product price; services: the agreed price or a refusal "Set up a price for this customer first"; VAT code: customer price → product → Sales default; rate from Accounting).
- `VatCalculator` (pure): before-VAT and VAT-inclusive lines, discounts, rounding per line (POS) or per rate with the difference given to the largest line (back office), totals by rate, custom VAT (one rate for all lines, or a typed amount), net + VAT = total always.
- Web: service prices on the customer details screen (current/history, set, end).
- Migration `20261207070213_AddSalesPricing` (adds `pi.Product.IsService`, `PriceIncludesVat`, `SalesVatCodeId` with the data step above; creates `sales.CustomerPrice`). **Not yet applied.**
- Tests: `VatCalculatorTests.cs` (13), `PricingTests.cs` (9, with the real PI catalog query), PI `SellingFieldsTests.cs` (4). 50 Sales, 110 PI and 238 Accounting tests pass. Commit `c47bfd8` (branch `sales-pos-spec`).

### 2026-12-07 (slice 2: customer directory, CRM link, promotion to Accounting customer)
- `Customer` and `CustomerContact` (`Entities/Customers.cs`, `Data/CustomerConfiguration.cs`, tables `sales.Customer`, `sales.CustomerContact`). Code given automatically (`CUS-00001`) when blank; `PhoneKey` (digits only) for duplicate checks; `ClientId` GUID (unique) for later POS/offline creation; `CrmCompanyId` and `AccountingPartyId` soft links (unique filtered indexes); `IsWalkIn` (one only, keeps code `WALK-IN`, cannot be deactivated, never promoted). Credit limit and payment terms on the customer.
- Walk-in customer moved here from slice 1: seeded by `SalesSeeder` when missing.
- `CustomerDirectoryService`: list (prospects/customers/inactive, search by name, code, email, contact or phone digits), details, save (a phone another customer has is refused unless "Save anyway"; contact changes of a customer copied to Accounting), activate/deactivate, `FindByPhoneAsync`, CRM search and **add from CRM** (copies name, address, primary contact; linked at once to the party CRM made when the company was won), **import from Accounting** (customer parties not in the directory come in linked; a prospect with the same CRM company is linked instead of duplicated).
- `CustomerPromotion` (`Request`, `EnsureAsync`): prospect → customer by creating or reusing the Accounting party, in the caller's transaction. Refuses the walk-in and inactive customers.
- Accounting: `Party.SalesCustomerId` + `LinkSalesCustomer` (unique filtered index per company/kind), contract `ISalesCustomerPartyService` / `SalesCustomerPartyRequest` / `CustomerPartyDto` in `SalesAccountingContracts.cs`, implemented by `Erp.Modules.Accounting/Services/SalesCustomerPartyService.cs` (reuses the CRM party of the same company; else creates on `Accounting:DefaultReceivableControlAccountCode` or the only active receivable control account; sets the CRM link on the new party so CRM's "won" handler finds it; audited as SalesCreate/SalesLink/SalesUpdate).
- Web: `CustomerController` (`Sales.Customer.View`, writes need `Sales.Customer.Manage`), views Customer/Index, Form, Details, Crm; dashboard link. Registrations in `Program.cs`.
- Migration `20261207065058_AddSalesCustomerDirectory` (adds `acc.Party.SalesCustomerId` + index, creates `sales.Customer`, `sales.CustomerContact`). **Not yet applied.**
- Tests: `CustomerDirectoryTests.cs` (16 tests, real `SalesCustomerPartyService` and chart template on the in-memory database: codes, contacts, permission, duplicate phone, walk-in rules, promotion and idempotency, code clash, inactive, two receivable accounts, no Accounting, contact flow-back, add from CRM with and without a won party, CRM search, import, list filters). 28 Sales, 106 PI and 238 Accounting tests pass. Commit `e0f1a67` (branch `sales-pos-spec`).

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
