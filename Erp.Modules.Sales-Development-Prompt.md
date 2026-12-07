# Development Prompt: Erp.Modules.Sales (Sales + Point of Sale)

## Role
You are a senior .NET architect building a new module, **Erp.Modules.Sales**, inside the existing ErpSolution. It covers back-office sales of products and services and a **Point of Sale (POS)** for products. Inspect the solution first and **follow its conventions exactly**: they are the ones used by `Erp.Modules.PurchaseInventory` and `Erp.Modules.Accounting` (see `CLAUDE.md`). Where this prompt conflicts with an existing convention, keep the convention and say so. Do not invent a parallel architecture.

## Assumptions (verify against the codebase, then confirm in your plan)
- Same shape as PurchaseInventory: Entities, DTOs, Enums, Data (EF configurations), Repositories, Services and Security in the module; one `AppDbContext`, the concrete repositories and `UnitOfWork` in Erp.Infrastructure; an `ISalesUnitOfWork` interface; manual DI in `Erp.Web/Program.cs`; MVC Area `Sales`; database schema `sales`; test project `Erp.Modules.Sales.Tests` on the same test setup as `Erp.Modules.PurchaseInventory.Tests`.
- **Modules do not reference each other.** Everything Sales needs from PurchaseInventory, CRM or Accounting goes through interfaces in `Erp.Core/Contracts/...`, implemented by the owning module (as `ISupplierPartyService`, `ICrmCustomerQuery` and the purchase-accounting contracts already do). Check what `Erp.Core/Contracts/Accounting/CustomerPartyContracts.cs` already offers before adding to it.
- Money is `decimal(18,4)` (or the project's money type), never floating point. Base currency BDT.
- Reuse existing building blocks instead of copying them where they can be shared: document numbering (`pi.Sequence` / `DocumentNumbers` pattern, own `sales.Sequence`), permission seeding through `IdentitySeeder`, the maker–checker rule (`*.Approval.Self` permission, not granted by default), the pure posting-builder pattern and idempotent sending to Accounting by source key.

## Agreed decisions (2026-12-07)
| Topic | Decision |
|---|---|
| Module | One new module `Erp.Modules.Sales`; POS lives inside it (own controllers, API, layout), not a separate module. |
| Customers | A **sales customer directory** (like the PI supplier directory). Entries come from a **CRM Company** (linked) or are created directly, including **at the POS**. Prospect → customer on first credit sale / confirmed order. |
| Item master | The product catalog stays in PurchaseInventory. Sales reads it through a contract. Products get an item type: **Stock** or **Service** (and Non-stock if useful). |
| Pricing | **One selling price per stock product.** **Service items are sold only at a customer-specific price**; no fallback price and no typing a price at sale time. |
| VAT | Each product/price stores a **VAT code (rate)** and a **`PriceIncludesVat` flag**. POS prices are VAT-inclusive; back-office prices are before VAT. Automatic VAT is calculated **per line** from the product's rate; the invoice shows a breakdown by rate. **Custom VAT** is an invoice-level override (another rate for the whole invoice or a typed VAT amount), with permission and reason. Net, VAT and total are always stored and shown separately. |
| Negative stock | **Allowed** for POS sales and back-office deliveries. PurchaseInventory's own issues and adjustments stay strict. |
| POS connectivity | **Online now**, designed so **offline (local storage + sync)** can be added later without redesign. |

## Deliverable order
1. Short discovery summary and a **module plan** (folder structure, entities, contracts to add in Erp.Core, changes needed in PurchaseInventory). Stop for approval if anything is ambiguous.
2. Work in the vertical slices below; keep the solution compiling and all tests (Accounting, PI, Sales) green after each slice.
3. After every step, update `Erp.Modules.Sales-Progress.md` (dated change-log entry at the top, files and migration names, commit hash once committed; adjust status table and known gaps). Do not edit this spec file.

### Slices
| # | Slice |
|---|---|
| 1 | Skeleton: project, schema `sales`, `ISalesUnitOfWork`, permissions (`Sales.*`, `POS.*`), settings (default VAT code, walk-in customer, accounts) |
| 2 | Customer directory: customers + contacts, import/link from CRM Company, promotion to an Accounting customer party |
| 3 | Pricing and VAT basics: item type, selling price, `PriceIncludesVat`, VAT code on products (PI change through contracts); customer service prices; VAT calculator; stock contract with negative-stock support |
| 4 | Sales quotations and sales orders (with per-line VAT and invoice-level custom VAT) |
| 5 | Deliveries (stock out, cost of goods sold), sales invoices, customer receipts, Accounting posting; cost correction for stock that went negative |
| 6 | Sales returns and credit notes |
| 7 | POS foundation: terminals, sessions (float, cash count), versioned POS API, master-data download with "changed since", sale submission by client sale id, POS customer quick-add |
| 8 | POS sale screen: barcode/search, cart, discounts, split payments, receipt print, returns at POS, X/Z reports, session posting to Accounting |
| 9 | Tests, README, offline design note (sync, merge of duplicate customers) |

---

## 1. Customer directory
- `Customer` (`sales.Customer`): `Id`, `Code` (auto `CUS-00001` when blank), `Name`, `Phone`, `Email`, `Address`, `BIN`/`TIN`, `CreditLimit`, `PaymentTermsDays`, `Status` (Prospect / Customer / Inactive), `IsWalkIn`, `CrmCompanyId?` (soft link), `AccountingPartyId?` (soft link), `ClientId` (GUID, unique; set by the POS device or the server), audit fields, row version.
- `CustomerContact` (`sales.CustomerContact`), same pattern as `SupplierContact`.
- **From CRM:** pick a CRM Company through `ICrmCustomerQuery`; copy name/contact data and keep `CrmCompanyId`. One CRM Company links to at most one directory customer (unique filtered index).
- **Direct entry** in the back office, and **quick-add at the POS** (name, phone, optional BIN). Before creating, check for an existing customer with the same phone and offer it.
- **Promotion:** the first confirmed sales order, posted invoice on credit, or POS credit sale creates the Accounting customer party through a Core contract (extend `CustomerPartyContracts.cs`) inside the same transaction, mirroring `SupplierPromotion`. Cash-only POS sales do not promote. The walk-in customer is never promoted; its cash sales post to a configured walk-in party or account.
- Screens: list (prospects / customers / inactive), details (contacts, prices, recent documents, balance from Accounting), form, CRM import.

## 2. Items, pricing and VAT
### Item master (PurchaseInventory, through contracts)
- Add to the PI product: `ItemType` (Stock / Service / Non-stock), `SellingPrice`, `PriceIncludesVat`, `SalesVatCodeId` (Accounting tax code), `Barcode` (indexed, unique when present) if not already there. Keep a selling-price history like the purchase price history.
- New contract `Erp.Core/Contracts/Inventory/IProductCatalogQuery`: get by id / barcode / search, list changed since a timestamp (for POS download), returning type, unit, selling price, inclusive flag, VAT code, active flag.
- Service items are not stocked: no stock movement, no cost of goods sold from stock.

### Prices
- **Stock products:** the product's `SellingPrice` (one price). A discount (line or invoice) is separate from the price and needs `Sales.Discount` above a configured limit.
- **Service items:** `CustomerPrice` (`sales.CustomerPrice`): `CustomerId`, `ProductId`, `Price`, `PriceIncludesVat`, `VatCodeId?` (default: product's), `ValidFrom`, `ValidTo?`, history kept. A service line is **refused** when the customer has no valid price ("set up a price for this customer first"). Users cannot type a service price on a document. Maintaining prices needs `Sales.Price.Manage`.
- Every document line stores the price, inclusive flag and VAT rate **as sold** (snapshot); later price changes never alter saved documents.

### VAT calculation
- Use Accounting's tax codes through a contract; do not hard-code rates.
- **Exclusive (back office):** `Net = Qty × Price − Discount`, `VAT = Net × Rate`, `Total = Net + VAT`.
- **Inclusive (POS):** `Total = Qty × Price − Discount`, `Net = Total ÷ (1 + Rate)`, `VAT = Total − Net`.
- When a document mixes inclusive and exclusive lines (e.g. a service price), each line is calculated by its own flag; totals are summed.
- **Rounding:** POS rounds VAT per line so the receipt total equals shelf prices exactly; back-office documents round per rate group on the invoice. Rounding rule lives in one `VatCalculator` (pure, unit tested).
- **Invoice-level custom VAT:** either one rate applied to all lines, or a typed VAT amount. Needs `Sales.Vat.Override` and a reason. Store `CalculatedVat`, `AppliedVat`, `VatOverridden`, `VatOverrideReason`, overridden by/at. Accounting posting uses `AppliedVat`.
- Every invoice, delivery copy and POS receipt shows **net, VAT (by rate) and total separately**, plus the seller's BIN. Mushak 6.3-style sales invoice fields and a sales register export: mark as "verify against current NBR rules"; do not present as authoritative.

## 3. Back-office sales flow
```
Quotation → Sales Order → Delivery (stock out) → Sales Invoice → Customer Receipt
Service lines: Order → Invoice (no delivery)
Return: Sales Return (stock back in) → Credit Note
```
- **Quotation** (`SQ-`): Draft / Sent / Accepted / Rejected / Expired; copy to an order.
- **Sales Order** (`SO-`): Draft → Approved (maker–checker as in PI; `Sales.Order.Approve`, `Sales.Approval.Self`) → Partially Delivered / Delivered → Closed / Cancelled. Credit-limit check on approval (warn or block by setting).
- **Delivery** (`DN-`): from an approved order, per warehouse; issues stock through the stock contract (negative allowed); records cost per line from the stock service. Reversal only whole, and only before invoicing.
- **Sales Invoice** (`INV-`): from delivered lines and/or service lines of one order (never more than delivered/ordered and not yet invoiced); due date from terms. Draft → Posted / Cancelled.
- **Customer Receipt** (`RCV-`): cash/bank/mobile wallet; allocated against invoices; advances allowed.
- **Return** (`SR-`) and **Credit Note** (`CN-`): against an invoice; stock back in at the cost it left with; VAT reversed at the original rate.
- Document numbers from `sales.Sequence` inside the saving transaction (same pattern as PI).

## 4. Stock and negative stock
- New contract `Erp.Core/Contracts/Inventory/IStockService`, implemented by PurchaseInventory on its existing stock ledger: `IssueForSale(productId, warehouseId, qty, date, sourceKey)` → cost; `ReturnFromSale(...)`; `GetAvailable(...)`. Idempotent by source key.
- Sales issues **may take the balance below zero** (setting per warehouse, default on). PI's own issues and adjustments keep refusing negative stock.
- **Costing:** an issue below zero is costed at the current average, or the last purchase cost when the balance is zero. When a receipt brings a negative balance back up, the difference between the receipt cost and the cost used for the units sold short is posted as a **cost-of-goods-sold adjustment**, not pushed into later stock cost. Test this carefully.
- **Backdating:** PI refuses stock leaving before the product's latest movement in that warehouse. Sales issues need a defined exception now (offline sales will arrive late): post at the server's receive time and keep the original sale time on the document, or relax the rule for sales. Choose one in the plan and document it.
- Reports: negative stock by warehouse, sales by product/customer/period, gross margin (sales net − cost).

## 5. Point of Sale (online now, offline-ready)
### Concepts
- **Terminal** (`sales.PosTerminal`): code, name, warehouse, receipt prefix (`T01`), device id, active.
- **Session** (`sales.PosSession`): one open session per terminal; opened with a cash float, closed with a counted cash amount per payment method; expected vs counted difference stored. X report (mid-shift) and Z report (close).
- **POS sale** (`sales.PosSale` + lines + payments): a paid, delivered invoice in one transaction (sale, payments, stock issue). Cash and credit (named customer) sales. Split payments: cash, card, mobile wallet, credit. Change due calculated.
- **POS return**: against the original receipt (search by receipt number), needs `POS.Return`; refund method recorded.

### Offline-ready rules (build these now even though POS is online-only)
1. **The client builds the complete sale** (lines, price snapshot, VAT, discounts, payments, totals) and submits it in one call. No server-side cart.
2. **Client-generated ids:** `ClientSaleId` (GUID) on every sale and `ClientId` on customers created at the POS, with unique indexes. Submitting the same sale twice returns the first result (idempotent).
3. **Terminal receipt number** (`T01-000123`) given on the device, plus the server's official invoice number. Both are printed/stored.
4. **Price and VAT are stored as sold.** The server validates them against its rules but keeps what was charged; differences beyond a tolerance are flagged for review, not rejected.
5. **Versioned JSON API** separate from the MVC pages: e.g. `/api/pos/v1/bootstrap`, `/products?changedSince=`, `/customers?changedSince=`, `/vatcodes`, `/sales` (POST), `/customers` (POST), `/sessions/open|close`. The same endpoints will serve the future sync.
6. **"Changed since" support** on products, prices, customers and VAT codes (`UpdatedAt` or row version), so the device can later keep a local copy (IndexedDB) up to date.
7. **Front-end data layer:** screens call a `posApi` module, never `fetch` directly, so it can later be swapped for "save locally, queue, sync" with a service worker.
8. Sale date/time from the device is stored separately from the server receive time.

### Screen
- Dedicated full-screen layout (no admin menu), keyboard and barcode-scanner friendly, touch friendly.
- Product search and barcode scan (client-side cache of the catalog), cart with quantity/discount, customer select or quick-add, payment dialog with split payments, receipt print (browser print, 80 mm thermal layout), session open/close screens.
- Vanilla JS or a light library already used in the solution; no SPA framework unless the solution already has one.

### Accounting from POS
- One **summary posting per closed session** (sales net by income account, VAT by rate, cost of goods sold, payments by method, cash over/short), idempotent by session key. Credit sales to named customers post to their party individually.

## 6. Accounting integration
- New contract(s) in `Erp.Core/Contracts/Accounting` (e.g. `SalesAccountingContracts`), mirroring `PurchaseAccountingContracts`: send drafts idempotently by source key; read voucher status live.
- Pure `SalesPostingBuilder` decides lines:
  - Invoice: Dr AR (customer) / Cr Sales Income (net) / Cr VAT Payable (applied VAT).
  - Delivery: Dr Cost of Goods Sold / Cr Inventory.
  - Receipt: Dr Cash/Bank / Cr AR.
  - Return / credit note: the reverse, at original rates and cost.
  - Negative-stock cost correction: Dr/Cr COGS against Inventory.
- `SalesPostingSettings`: income, VAT payable, COGS, inventory, discount (if separate), cash over/short, walk-in party, POS payment-method accounts.
- Accounting's rules (preview, approval, period lock) apply to everything sent.

## Security & permissions
`Sales.Customer.View/Manage`, `Sales.Price.Manage`, `Sales.Quotation.Manage`, `Sales.Order.Manage/Approve`, `Sales.Delivery.Post`, `Sales.Invoice.Manage/Post`, `Sales.Receipt.Manage`, `Sales.Return.Manage`, `Sales.Discount`, `Sales.Vat.Override`, `Sales.Posting.Manage`, `Sales.Approval.Self`, `Sales.Report.View`; `POS.Sell`, `POS.Session.Manage`, `POS.Return`, `POS.Discount`, `POS.Customer.Create`, `POS.Terminal.Manage`. Admin gets defaults through the seeder (not `*.Approval.Self`). Creator ≠ approver by default.

## Data & technical requirements
- Tables at minimum: `Customer`, `CustomerContact`, `CustomerPrice`, `Quotation(+Line)`, `SalesOrder(+Line)`, `Delivery(+Line)`, `SalesInvoice(+Line, +VatSummary)`, `CustomerReceipt(+Allocation)`, `SalesReturn(+Line)`, `CreditNote`, `PosTerminal`, `PosSession(+Count)`, `PosSale(+Line, +Payment)`, `SalesPostingSettings`, `Sequence`.
- Row-version concurrency on documents and on order lines that are delivered/invoiced from (avoid the PI requisition-line gap).
- All multi-table work through `ExecuteInTransactionAsync`.
- Migrations in Erp.Infrastructure (`dotnet ef migrations add ... --project Erp.Infrastructure --startup-project Erp.Web`); PI product changes in their own migration.

## Testing & quality
- Unit tests: `VatCalculator` (inclusive/exclusive, rounding, mixed lines, override), `SalesPostingBuilder` (every document, balanced), pricing rules (no service price → refused).
- Service tests (EF in-memory, as in PI): order → delivery → invoice → receipt; returns; negative stock and the cost correction; customer promotion (from CRM, direct, POS); idempotent POS sale submission (same `ClientSaleId` twice); session close totals; maker–checker.
- Note the in-memory limits (transactions, row versions, unique indexes) in the known gaps, as PI does.

## Output expectations
- Explain key decisions briefly; list assumptions and open questions at the end of the plan.
- Provide migrations, seed data (permissions, walk-in customer, default terminal) and a module README (architecture, flows, how POS will go offline).
- Do not skip the offline-ready rules in section 5, even though offline itself is not built now.
