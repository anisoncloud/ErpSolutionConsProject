# Erp.Modules.PurchaseInventory - Progress Log

Same working rules as Accounting: update this file after every step (what was done, files/migration names, commit hash once committed), and keep the status table and known gaps current.

## Decisions (defaults agreed 2026-12-02)
- Modular monolith, same conventions as the other modules: per-module Entities/DTOs/Repositories/Services, one `AppDbContext` and `UnitOfWork` in Erp.Infrastructure, MVC Area `PurchaseInventory`, manual DI in `Program.cs`, schema `pi`.
- **One supplier master, in Accounting** (party of kind Supplier). This module reaches it through `Erp.Core/Contracts/Accounting/ISupplierQuery`; it never references Accounting. Supplier links are soft (no foreign key across modules).
- Quotations are entered by hand (no supplier portal or email). Stock valuation: weighted average cost. Stock is posted to Accounting at GRN (perpetual). Several warehouses from day one.
- The old empty `Erp.Modules.Inventory` stub is left alone.

## Status by slice

| # | Slice | Status |
|---|---|---|
| 1 | Skeleton, product categories, units, products, price history, product-supplier links | Done (migration applied 2026-12-02) |
| 2 | RFQ, quotation, comparison, negotiation, award | Done (migration applied 2026-12-02) |
| 3 | Requisition + approval, purchase order, order tracking | Done (migration applied 2026-12-02) |
| 4 | Warehouses, goods receipt, inspection, GRN, stock movements and balances | Not started |
| 5 | Stock issue, adjustments, stock reports | Not started |
| 6 | Accounting integration: supplier invoice from receipt, 3-way match, events | Not started |
| 7 | Tests, README | Not started |

## Known gaps
- Tests cover the domain rules and the comparison (slice 2); the services and controllers are not tested (they need a database).
- No audit trail on catalog changes (only CreatedBy/UpdatedBy); Accounting's audit service is not shared.
- The "stocked" flag can still be changed after stock exists; that guard comes with the stock ledger (slice 4).
- No search box on the category tree; no import/export.
- Roles: only `Admin` receives the `PI.*` permissions. Other roles must be granted `PI.Product.View` / `PI.Product.Manage` by hand.

- RFQ: lines and suppliers are fixed once sent; the form shows 3 spare rows (save and edit again for more). The award takes a whole quotation: no split of lines between suppliers. No PO is created from the award yet (slice 3). No email or print of the RFQ. Quotation attachments (PDF) are not stored.
- Award is one permission (`PI.Rfq.Award`); nothing stops the person who ran the RFQ from also awarding it if they hold both.
- Document numbers (`RFQ-2026-0001`) come from `pi.Sequence`, taken inside the saving transaction; two users saving the first document of a year at the same instant get a "try again" message.

- Purchasing: prices on orders are before tax (VAT is handled on the supplier invoice in Accounting). No approval limits by amount: any holder of `PI.Order.Approve` can approve any order. No amendment of an approved order (cancel and recreate). No over-receipt tolerance: receiving more than ordered is refused. A requisition is ordered with one supplier per click (the open quantities); split a requisition by editing the draft order and ordering the rest again. Receiving (slice 4) must call `PurchaseOrder.RegisterReceipt` / `ReverseReceipt`; nothing does yet, so received quantities stay 0.
- Self-approval: the person who prepared a requisition or order cannot approve it unless their role holds `PI.Approval.Self`, which no role gets by default (so a single Admin cannot approve their own documents; add a second user, or grant it on purpose).

## Change log (newest first)

### 2026-12-02 (slice 3: requisitions, purchase orders, tracking)
- `PurchaseRequisition` (Draft, Submitted, Approved, Ordered, Cancelled) with lines that track how much is on orders; `PurchaseOrder` (Draft, Submitted, Approved, Sent, PartiallyReceived, Received, Closed, Cancelled) with `RegisterReceipt`/`ReverseReceipt` ready for goods receiving, overdue rule, close-short, cancel. Maker-checker on both (`Rules.CheckApprover`); "send back" returns the document to draft with the reason.
- `PurchasingService`: create orders from an approved requisition (price from the supplier link, else the product price; reserves the quantities on the requisition), from an awarded RFQ (winning quotation, once only), or by hand. Editing draft order lines keeps the requisition's ordered quantities in step; cancelling an order gives them back.
- `DocumentNumbers` helper for gap-free numbers (PR-, PO-, RFQ-); `ProcurementService` now uses it.
- **Fix (slice 2):** saving a new RFQ returned the id before the insert, so it redirected to id 0 ("not found"). All three create paths now save first. (Found while writing slice 3.)
- Permissions: `PI.Requisition.View/Manage/Approve`, `PI.Order.View/Manage/Approve`, `PI.Approval.Self`.
- UI: requisition list/form/details, order list with "Open" and "Overdue" filters and received-% bar, order form/details/print view, "Create purchase order" on an awarded RFQ and on an approved requisition, dashboard links.
- Migration `AddPurchasing` (4 tables in `pi`), applied to the local database on 2026-12-02. 44 tests pass in `Erp.Modules.PurchaseInventory.Tests` (21 new). Web UI not exercised in a browser. Not committed.

### 2026-12-02 (slice 2: RFQ, quotations, comparison, negotiation, award)
- Aggregate `Rfq` (Draft, Sent, Closed, Awarded, Cancelled) with `RfqLine`, `RfqSupplier`, `SupplierQuotation`, `QuotationLine`, `NegotiationNote`, and `PiSequence` for gap-free numbers. All rules live on the aggregate: draft-only edits, one quotation per invited supplier, prices and quantities positive, quotation lines must belong to the RFQ, price changes written to the negotiation log, award needs a reason, a quotation covering every line and not expired, the others are rejected.
- `ComparisonBuilder` (pure): per-line lowest price and lowest total (only among complete, unexpired, non-rejected quotations); `ProcurementService` ties it to products and Accounting supplier names via `ISupplierQuery`. Awarding also updates (or creates) the supplier link on each product with the winning price, date and lead time, in the same transaction.
- Permissions `PI.Rfq.View`, `PI.Rfq.Manage`, `PI.Rfq.Award` (Admin gets them on next start via the seeder).
- UI: RFQ list, form, details, record/edit quotation with negotiation log, comparison grid with award. Dashboard link added.
- Migration `AddProcurementRfq` (7 tables in `pi`), applied to the local database on 2026-12-02. New project `Erp.Modules.PurchaseInventory.Tests`: 23 tests pass (rules, comparison); Accounting 238 still pass. Web UI not exercised in a browser. Not committed.

### 2026-12-02 (slice 1: skeleton and product catalog)
- New project `Erp.Modules.PurchaseInventory` (added to the solution, Infrastructure and Web references). Entities: `UnitOfMeasure`, `ProductCategory` (tree, max 5 levels, no cycles), `Product`, `ProductPrice` (append-only history, written on create and on every price change), `SupplierProduct` (supplier link with SKU, last price, lead time, minimum quantity, one preferred supplier per product).
- `ProductCatalogService` (units, categories, products, price history, supplier links); every write checks `PI.Product.Manage`. `ISupplierQuery` is optional: without Accounting the catalog works and only supplier links are unavailable.
- Contract `Erp.Core/Contracts/Accounting/SupplierContracts.cs` (`ISupplierQuery`, `SupplierLookupDto`) implemented by `Erp.Modules.Accounting/Services/SupplierQuery.cs`.
- Wiring: `IPurchaseInventoryUnitOfWork` implemented by the shared `UnitOfWork` (generic repositories), `ApplyPurchaseInventoryModule` in `AppDbContext`, `AddPurchaseInventoryModule` (one policy per permission), `PurchaseInventorySeeder` (grants Admin, seeds 8 units and a General category on an empty catalog), `WebPurchaseInventoryUserContext`.
- UI (Area `PurchaseInventory`): Dashboard, Categories (tree, add sub-category, activate/deactivate), Units, Products (search, category filter, details with suppliers and price history), nav link "Purchase & Inventory".
- Migration `AddPurchaseInventoryCatalog` (5 tables in schema `pi`), applied to the local database on 2026-12-02. Build clean. Web UI not yet exercised in a browser. Not committed.
