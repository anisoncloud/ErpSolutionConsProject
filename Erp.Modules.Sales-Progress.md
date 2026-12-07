# Erp.Modules.Sales - Progress Log

Built against `Erp.Modules.Sales-Development-Prompt.md` (read-only spec). After every step (a slice, a feature, a migration, a fix, tests), update this file in the same turn: add a dated entry at the top of the change log (what was done, files/migration names, commit hash once committed) and adjust the status table and known gaps. Do not edit the spec file.

## Status by slice

| # | Slice | Status |
|---|---|---|
| 1 | Skeleton, permissions, settings | Done (migration `AddSalesModule` applied; screens not tried in a browser) |
| 2 | Customer directory, CRM link, promotion to Accounting customer | Done (migration `AddSalesCustomerDirectory` applied; screens not tried in a browser) |
| 3 | Item type, selling price, VAT code/inclusive flag, customer service prices, VAT calculator (stock contract moved to slice 5) | Done (migration `AddSalesPricing` applied; screens not tried in a browser) |
| 4 | Quotations and sales orders | Done (migration `AddSalesQuotationsOrders` applied; screens not tried in a browser) |
| 5a | Stock contract with negative stock, negative-stock cost correction, deliveries, cost-of-sales posting | Done (migration `AddSalesDeliveries` applied; screens not tried in a browser) |
| 5b | Sales invoices and their Accounting posting (VAT as charged); credit check counts unpaid invoices | Done (migration `AddSalesInvoices` applied; screens not tried in a browser) |
| 5c | Customer receipts allocated to invoices, advances | Done (migration `AddSalesReceipts` applied; screens not tried in a browser) |
| 6 | Returns and credit notes | Not started |
| 7 | POS foundation: terminals, sessions, versioned API, master-data download, client sale id, customer quick-add | Not started |
| 8 | POS sale screen, payments, receipt, X/Z reports, session posting | Not started |
| 9 | Tests, README, offline design note | Not started |

## Decisions (2026-12-07, with the user)
- **Slice 5 is built in three parts** (5a, 5b, 5c), each tested, logged and committed separately.
- **Stock dates for sales (spec section 4, "Backdating"):** a sales stock movement and its cost of sales are dated on the **server's date** when the stock moves; the sales document keeps its own date (delivery date, later the POS sale time). Purchase & Inventory's "no stock leaving before the latest movement" rule is unchanged. A sale recorded days late shows its stock and cost on the day it was recorded.
- **Receipts (slice 5c):** a receipt reaches Accounting at once, unmatched (an advance there); each match of a receipt to an invoice is its own entry on Send to Accounting, sent once Accounting has posted both documents, and applied there at once. The money goes to a cash or bank account of Accounting's chosen on each receipt (method and reference are recorded too). A posted receipt's advance can be matched to any unpaid invoice of the customer later.
- **Invoice VAT to Accounting (slice 5b):** Sales sends the VAT **as charged** (amount per tax code, including custom VAT and per-rate rounding) through a new sales-invoice call on Accounting, which checks the codes and posts those amounts, so the ledger matches the printed invoice. This changes the Accounting module.

## Known gaps
- Offline POS (local storage and sync) is deliberately not built; the online POS follows the offline-ready rules in spec section 5.
- Customer promotion: approving a sales order (slice 4) and posting an invoice (slice 5b) promote a prospect. POS credit sales (slice 8) will call `CustomerPromotion.EnsureAsync` too.
- Customer directory: CRM changes to a company (name, contact) are not copied to the directory entry after it is added (Accounting's party does get them through its own CRM handler). A deleted Accounting party leaves the directory entry pointing at it (same as suppliers). No name matching against hand-made Accounting customers (import them first, or a second party is created). Contacts are replaced as a whole on save (2 spare rows on the form). Balance, prices and documents on the details screen come with later slices. No merge tool for duplicate customers yet (planned with offline POS).
- POS quick-add is not built yet (slice 7); `Customer.Create` already takes a client-made `ClientId` and `FindByPhoneAsync` is the duplicate check it will use.
- Settings hold no inventory account on purpose: the inventory side of cost of goods sold comes from Purchase & Inventory's posting settings through the stock contract (read when sending), so the two modules cannot disagree.
- Roles: only `Admin` receives the `Sales.*` / `POS.*` permissions (all but `Sales.Approval.Self`). Other roles must be granted by hand.
- `SalesAccountingGateway` (the real Accounting side) has no test of its own yet; the settings and pricing tests use a fake gateway.
- Pricing: one selling price per product (no price lists, no quantity breaks, no promotions). Customer prices are for services only. Product price changes apply at once (no future-dated product price); customer prices can start on a future date. Ending or replacing a price needs `Sales.Price.Manage`; no approval of price changes. Quotations and orders use `PricingService.PriceAsync` and `VatCalculator` (per-rate rounding); invoices (slice 5) and the POS (slice 8) will too.
- VAT: a typed VAT amount (custom VAT) keeps every line's net and changes the total, also for VAT-inclusive lines. The rate comes from Accounting's tax code as it is today; a document will store the rate it used.
- Quotations and orders (slice 4):
  - The credit check counts unpaid invoices less advances (receipts not matched), plus what open approved orders still have to invoice, plus the order being approved. It runs at order approval only, not on save, submit or invoice posting. A closed order's delivered-but-not-invoiced goods are not counted.
  - "Expired" is worked out from the valid-until date, not stored; the list filters it in memory (500 newest quotations).
  - The item picker is a plain drop-down of up to 1000 active items (no search-as-you-type), with 3 blank rows per save, as in PI.
  - An order is changed only as a draft (sending it back returns it to draft). No order amendment after approval, no printing, no PDF or email of a quotation yet.
  - An order from a quotation keeps the quoted prices, VAT and custom VAT (who and why carry over); the quotation is not re-checked for VAT permission at acceptance.
  - In-memory tests cannot check transactions, row versions, check constraints or the unique `Number` index.
- Stock and deliveries (slice 5a):
  - A goods receipt that settled a shortfall can still be reversed later (if enough stock is left); the cost correction it made stays.
  - Cost corrections are made by every inbound movement into negative stock (receipts, adjustments in, PI issue reversals, sales returns) and are all posted by Sales to cost of goods sold, whichever document caused them.
  - Inventory in the ledger = Purchase & Inventory's entries (receipts, issues, adjustments) + Sales' entries (deliveries, reversals, corrections), sent from two posting screens.
  - Draft deliveries reserve nothing; posting re-checks what is still to deliver. Several warehouses per order are possible, one per delivery.
  - No delivery note print, no negative-stock report (spec section 4, planned with the reports), no availability check on the order itself.
  - The posting screen lists the newest 500 deliveries and 500 corrections. The stock card links sale movements to the Sales delivery screen (POS sales will need their own link).
  - The stock service runs inside the Sales transaction on the same database context; in-memory tests cannot check rollback, row versions or the unique `SourceKey` index.
- Invoices (slice 5b):
  - One invoice per order (no invoice across several orders), always at the order's prices, discounts and custom VAT; no change of VAT on the invoice itself. A typed VAT amount on the order is shared by net invoiced (the invoice that completes the order takes the rest); a closed-short order's invoices may then add up to less than the typed amount.
  - Posting works the invoice out again against the order as it is then, so a draft saved before another invoice was posted gets the right share. Draft invoices reserve nothing.
  - The invoice's VAT is stored by VAT code (`SalesInvoiceVat`) and sent to Accounting exactly so. Income goes to the product or service income account by line; `SalesDiscountAccount` is not used yet (discounts reduce income), because a sales voucher's counter lines are all credits.
  - A posted invoice cannot be cancelled or changed: credit notes come in slice 6. An invoice whose customer could not be made an Accounting customer (Accounting not available) cannot be sent until it is.
  - No invoice print or PDF, no Mushak 6.3 layout, no sales register yet. The order keeps its delivery status (there is no "invoiced" order status); the order screen lists its invoices.
  - In-memory tests cannot check transactions, row versions or the unique invoice number.
- Receipts (slice 5c):
  - A posted receipt cannot be changed, cancelled or reversed in Sales (a bounced cheque is not handled yet), and a match cannot be undone. If Accounting reverses a receipt or invoice voucher, Sales is not told.
  - Matches between Sales and Accounting can disagree for a while: a match waits until Accounting has posted both documents, and an Accounting user can also match by hand there.
  - One customer per receipt; no receipt across customers, no bank charges or discounts taken on payment, no write-off of small differences, no customer statement or aging in Sales (Accounting has them).
  - Draft receipts' matches reserve nothing; posting re-checks what is unpaid. Matching an advance later is applied on that day.
  - The cash/bank account list comes from Accounting; without Accounting a receipt cannot be recorded.
- `IProductCatalogQuery.ListChangedSinceAsync` loads all matching products and sorts in memory (fine for a back-office catalog; revisit for POS sync in slice 7).

## Change log (newest first)

### 2026-12-07 (slice 5c: customer receipts, matches, advances)
- Decisions recorded above (receipts and matches sent separately; account chosen on each receipt; advances matched later).
- Entities (`Erp.Modules.Sales/Entities/Receipts.cs`): `CustomerReceipt` (`RCV-`; method Cash / Bank transfer / Cheque / Mobile wallet / Card; reference required for cheque, transfer and wallet; Accounting cash/bank account code and name; amount; Draft → Posted / Cancelled; advance = posted amount not matched) and `ReceiptAllocation` (invoice, amount, applied, applied on). `SalesInvoice.PaidAmount`, `Unpaid` and `ApplyPayment`.
- `CustomerReceiptService` (`ICustomerReceiptService`, needs `Sales.Receipt.Manage`): list, details, new form with the customer's unpaid invoices (oldest due first), save, post (re-checks and pays the invoices, promotes the customer, one transaction), cancel a draft, match an advance later (suggests oldest due first), payments of an invoice.
- `SalesPostingService`: `RCV:{id}` (receipt voucher, unmatched) and `MATCH:{allocation id}` (waits, with the reason shown, until Accounting has posted the receipt and the invoice; "Send all" skips waiting matches). Rows show "Matched" once applied.
- Credit check: unpaid invoices less advances.
- Accounting (see `Erp.Modules.Accounting-Progress.md`): receipt and match calls, sourced allocations, `LockedToSource`.
- Web: `ReceiptController` (Index, Form with customer reload, Details, Match), invoice screen (paid, unpaid, payments, "Record a receipt"), posting screen (matched / waiting), dashboard link.
- Migration `20261207082044_AddSalesReceipts` (tables `sales.CustomerReceipt`, `sales.ReceiptAllocation`; `sales.SalesInvoice.PaidAmount` with a check constraint; `acc.Allocation` source columns and index; `acc.Voucher.TaxAsCharged` renamed `LockedToSource`). Applied.
- All Sales migrations, `AddSalesModule` through `AddSalesReceipts`, are now applied to the local database (reported by the user, confirmed with `dotnet ef migrations list`); the "not yet applied" notes in the entries below are historical.
- Tests: `ReceiptTests.cs` (8: matching and advance, refused matches, two drafts, advance matched later, recording rules and permission, sending receipt and waiting match, credit check with advances, entity rules); the fake Accounting now posts vouchers on request and checks matches. 91 Sales, 121 PI and 242 Accounting tests pass. Commit `2bcdd32` (branch `sales-pos-spec`).

### 2026-12-07 (slice 5b: sales invoices, VAT as charged, credit check)
- Entities (`Erp.Modules.Sales/Entities/Invoices.cs`): `SalesInvoice` (`INV-`, one order, due date from the order's terms, Draft → Posted / Cancelled, Accounting party fixed when posted), `SalesInvoiceLine` (as sold, linked to its order line), `SalesInvoiceVat` (VAT per code: rate used, base, amount). `SalesOrder.Invoiceable` (goods: delivered, services: ordered, minus invoiced) and `RegisterInvoice`.
- `InvoiceCalculator` (pure): a part of a line takes its share of the line's discount, worked out on the running invoiced quantity so the parts add up; VAT per rate like the order; custom rate kept; a typed VAT amount shared by net with the last invoice taking the rest; VAT by code adds up to the invoice's VAT.
- `SalesInvoiceService` (`ISalesInvoiceService`): list, details, per-order list, new form from an order, save (needs `Sales.Invoice.Manage`), post (needs `Sales.Invoice.Post`; recalculates against the order, counts the quantities on the order and promotes the customer to Accounting, in one transaction), cancel a draft. Custom VAT on an invoice keeps who set it on the order, and when.
- `SalesPostingService`: posted invoices are listed as `INV:{id}` and sent through Accounting's new `CreateDraftSalesInvoiceAsync` (income per account and VAT code, VAT per code as charged, the customer's Accounting party, due date). Accounts are now checked per entry, so an invoice needs only the income accounts and a delivery only cost of sales and inventory.
- Credit check on order approval: unpaid invoices + the part of open orders not invoiced yet + this order (was: open orders + this order). The message shows each part.
- Accounting (see `Erp.Modules.Accounting-Progress.md`): the sales-invoice call, `TaxCalculator.Charged`, `Voucher.TaxAsCharged`.
- Web: `InvoiceController` (Index, Form, Details), order screen (Create invoice, invoices list), dashboard link, posting screen text.
- Migration `20261207080330_AddSalesInvoices` (tables `sales.SalesInvoice`, `sales.SalesInvoiceLine`, `sales.SalesInvoiceVat`; `acc.Voucher.TaxAsCharged`). **Not yet applied.**
- Tests: `InvoiceTests.cs` (10: form offers delivered goods and services, posting and promotion and due date, over-invoicing and double drafts, discount shares, typed VAT shared, custom rate, sent to Accounting once with VAT as charged, cancel and permissions, credit check with unpaid invoices, calculator guard); test fakes moved to `Fakes.cs`. 83 Sales, 121 PI and 241 Accounting tests pass. Commit `f0cd2c7` (branch `sales-pos-spec`).

### 2026-12-07 (slice 5a: stock contract, negative stock, deliveries, cost of sales)
- Decisions recorded above: slice 5 in three parts; sales stock moves on the server's date; invoice VAT sent as charged (5b).
- Contract `Erp.Core/Contracts/Inventory/StockContracts.cs`: `IStockService` (warehouses, availability, `IssueForSaleAsync`, `ReturnFromSaleAsync`, inventory account, cost corrections), idempotent by source key, called inside the caller's transaction; `StockRejectedException`.
- Purchase & Inventory:
  - `StockBalance.IssueForSale` (below zero at the average cost; at the last purchase cost when nothing is in stock), `ShortfallCorrection`/`ApplyCorrection` (goods arriving into negative stock: the units sold short get the new cost, the difference is a cost correction, the rest of the stock is valued at the new cost).
  - Corrections applied on goods receipts, adjustments in and issue reversals (`StockLedger.CorrectShortfallAsync`, movement type `NegativeStockCorrection`, no quantity). New movement types `SaleIssue`, `SaleReturn`; `StockMovement.SourceKey` (unique when present).
  - `Warehouse.AllowNegativeSales` (default on; on the warehouse screen). PI's own issues and adjustments still refuse negative stock.
  - `SalesStockService` implements `IStockService`. The stock card shows sale and correction movements.
- Accounting: `ISalesPostingGateway` (draft journals, find by source key) implemented by `SalesAccountingGateway`.
- Sales:
  - `Delivery` / `DeliveryLine` (`Entities/Deliveries.cs`, `DN-`): draft from an approved order (goods lines still to deliver; services are not delivered), one warehouse, delivery date not in the future; post (stock out through `IStockService`, cost per line, stock date = server date); cancel a draft; reverse a posted delivery as a whole while not invoiced (goods back at the same cost).
  - `SalesOrder`: `RegisterDelivery`, `ReverseDelivery`, status Approved → Partly delivered → Delivered from the goods lines, `Close` (short, with a reason; refused while a draft delivery is open).
  - `DeliveryService` (`IDeliveryService`), `SalesPostingBuilder` (pure), `SalesPostingService` (`ISalesPostingService`: deliveries, reversals and cost corrections as draft journals, Dr cost of goods sold / Cr Purchase & Inventory's inventory account, dated on the stock date).
  - Web: `DeliveryController` (Index, Form, Details), `PostingController` ("Send to Accounting"), order screen (Deliver goods, deliveries, Close short), dashboard links, PI warehouse screen and stock card.
- Migration `20261207074228_AddSalesDeliveries` (`pi.Warehouse.AllowNegativeSales` = 1 for existing warehouses, `pi.StockMovement.SourceKey` with its unique index, `sales.SalesOrder.CloseReason`, tables `sales.Delivery`, `sales.DeliveryLine`). **Not yet applied.**
- Tests: PI `Services/SalesStockTests.cs` (11: below zero at average and at last purchase cost, correction up and down and partial, idempotency, warehouse refusal, services, returns, PI issues still refused, adjustment correction, balance arithmetic); Sales `DeliveryTests.cs` (10: form, posting and order status, over-delivery and double drafts, reversal, cancel and close, permission, cost-of-sales journals and idempotent sending, corrections, missing accounts, builder). 73 Sales, 121 PI and 238 Accounting tests pass. Commit `9d65e2a` (branch `sales-pos-spec`).

### 2026-12-07 (slice 4: quotations and sales orders)
- Entities (`Erp.Modules.Sales/Entities/Documents.cs`): shared `SalesDocument` header (customer, date, notes, net, calculated VAT, VAT, total, custom VAT rate or amount with reason, who and when, row version) and `SalesLine` (item code/name/unit/kind and price, VAT-inclusive flag, discount, VAT code and rate, customer price id, net/VAT/total, all stored as sold). `Quotation` (`SQ-`; Draft → Sent → Accepted / Rejected / Cancelled; Expired from the valid-until date) and `SalesOrder` (`SO-`; Draft → Submitted → Approved; sent back to draft with a reason; cancelled with a reason; delivered/invoiced quantities on the lines, guarded by a row version, for slice 5).
- `DocumentPricer`: lines are never typed with a price. A saved line keeps its price unless "re-price" is ticked, its item changed, or the customer changed; a new line is priced by `PricingService`. A line discount above the settings limit needs `Sales.Discount`; a new or changed custom VAT needs `Sales.Vat.Override` and a reason. VAT rounded per rate. The walk-in customer is refused (POS only).
- `QuotationService` (`IQuotationService`): list, details, save, send, accept (makes a draft order at the quoted prices and VAT, in one transaction), reject, cancel. Needs `Sales.Quotation.Manage` (accept also `Sales.Order.Manage`).
- `SalesOrderService` (`ISalesOrderService`): list, details, save, submit, approve (maker-checker; credit limit check; promotes a prospect to an Accounting customer through `CustomerPromotion`, all in one transaction), send back, cancel.
- Settings: `DiscountLimitPercent` (5), `CreditLimitAction` (Block or Warn), `QuotationValidDays` (30), on the settings screen.
- `PricingService.ListSellableItemsAsync` for the item picker; `LinePrice` gained the unit code.
- Web: `QuotationController` and `OrderController` in the Sales area with Index/Form/Details views, shared `_DocumentLines` (customer, items, custom VAT) and `_DocumentTotals` (lines, VAT by rate, net/VAT/total, custom VAT note) partials, a warning alert, dashboard links. Viewing needs `Sales.Order.View`.
- Migration `20261207071643_AddSalesQuotationsOrders` (settings columns, with 5% / Block / 30 days for the existing settings row; tables `sales.Quotation`, `QuotationLine`, `SalesOrder`, `SalesOrderLine`). **Not yet applied.**
- Tests: `DocumentTests.cs` (13): pricing and totals, kept vs refreshed prices, re-pricing on a customer change, service price required, walk-in/duplicate/empty lines refused, discount limit, custom VAT (permission, reason, who, rate and removal), maker-checker and promotion, send back, credit limit block/warn/cancelled orders, quotation accepted into an order at quoted prices, expiry, cancel and permissions. 63 Sales and 110 PI tests pass. Commit `7478df4` (branch `sales-pos-spec`).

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
