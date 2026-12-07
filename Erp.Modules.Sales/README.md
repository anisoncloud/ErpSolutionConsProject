# Erp.Modules.Sales

Selling for the ERP, covering both back-office sales of products and services and the point of sale (POS, the till). It holds the
customer directory, selling prices and VAT, quotations, sales orders, deliveries, sales invoices, customer receipts, returns and credit notes. The till side has
terminals, sessions, sales, returns and X/Z reports. Everything is sent to Accounting as draft vouchers.
Progress and known gaps: [`../Erp.Modules.Sales-Progress.md`](../Erp.Modules.Sales-Progress.md). Spec:
[`../Erp.Modules.Sales-Development-Prompt.md`](../Erp.Modules.Sales-Development-Prompt.md). How the till will work offline:
[`POS-Offline-Design.md`](POS-Offline-Design.md).

## Architecture

Follows the solution's modular-monolith convention (see the repository `CLAUDE.md`). Database schema: `sales`.

| Where | What |
|---|---|
| `Erp.Modules.Sales` | Entities (with their rules), DTOs, services, `ISalesUnitOfWork`, EF configuration, permissions |
| `Erp.Infrastructure` | `UnitOfWork`, `AppDbContext`, migrations, `SalesSeeder` |
| `Erp.Web/Areas/Sales` | Back-office controllers and Razor views; the till page (`Pos/Index`) and its printable slips |
| `Erp.Web/Controllers/Api/PosApiController.cs` | The versioned POS API, `api/pos/v1` |
| `Erp.Web/wwwroot/js/pos` | `pos-api.js` (the only code that calls the server) and `pos-till.js` (the till screen) |
| `Erp.Core/Contracts` | What Sales uses from other modules (below) |
| `Erp.Modules.Sales.Tests` | xUnit tests of the rules and the services |

Sales never references another module. It uses these contracts, and each one is an optional constructor argument:

| Contract | Owner | Used for |
|---|---|---|
| `IProductCatalogQuery` | Purchase & Inventory | Products, item kind (stock / non-stock / service), selling price, VAT code, barcode, changes since |
| `IStockService` | Purchase & Inventory | Issuing stock for deliveries and POS sales, taking it back for returns, the inventory account |
| `ISalesCustomerPartyService` | Accounting | Making a directory customer an Accounting customer party, and copying contact changes to it |
| `ISalesAccountingGateway` | Accounting | Posting accounts and output VAT codes for settings and pricing |
| `ISalesPostingGateway` | Accounting | Draft journals, sales invoice and credit note vouchers, receipts, matches, voucher status |
| `ICrmCustomerQuery` | CRM | Finding CRM companies to add to the directory |

## Customers

The **customer directory** (`sales.Customer` + contacts) is the one list every sales document points to. A customer is added
directly, from a CRM company (linked), or by importing Accounting's customers. It can also be added at the till, with a
**client id** made on the device. A new customer is a **prospect**. It becomes a customer, and gets an Accounting customer party in the
same transaction, when its first order is approved, its first invoice is posted, or it first buys on credit at the till. The
**walk-in customer** (`WALKIN`) is for anonymous till sales and is never promoted. Phone numbers are matched by their digits to warn
about duplicates.

## Prices and VAT

- Goods have **one selling price** (in the product catalog), stored with its VAT code and a **price includes VAT** flag. Services sell
  only at a **customer price** agreed with that customer (dated). There is no fallback price, and a price cannot be typed in.
- `VatCalculator` works out each line: quantity × price − discount, then VAT per line (POS) or rounded per rate (documents), with
  totals by rate. A **custom VAT** (another rate for the whole document, or a typed VAT amount) needs `Sales.Vat.Override` and a
  reason.
- Every document stores net, VAT and total per line as charged, and sends the VAT **as charged** to Accounting.

## Back-office flow

```
Quotation --send, accept--> Sales order --submit, approve (credit check)--> Delivery --post: stock out, cost--> Invoice --post--> Receipt (matched)
                                                                          \--> Return --approve: stock back--> Credit note (matched)
```

| Document | Number | States |
|---|---|---|
| Quotation | `SQ-` | Draft, Sent, Accepted, Rejected, Cancelled (Expired is worked out from the date) |
| Sales order | `SO-` | Draft, Submitted, Approved, PartiallyDelivered, Delivered, Closed, Cancelled |
| Delivery | `DN-` | Draft, Posted, Cancelled, Reversed |
| Sales invoice | `INV-` | Draft, Posted, Cancelled |
| Customer receipt | `RCV-` | Draft, Posted, Cancelled |
| Sales return | `SR-` | Draft, Submitted, Approved, Cancelled |
| Credit note | `CN-` | Draft, Submitted, Approved, Cancelled |

Numbers are gap-free per type and year (`sales.Sequence`) and taken inside the saving transaction.

## Point of sale

| Thing | Number | What |
|---|---|---|
| Terminal | `T01` | Warehouse, receipt prefix, and the one device linked to it |
| Session | `SES-` | Opened with a cash float; closed with a **blind count** per method (cash, card, mobile wallet) |
| POS sale | `POS-` + receipt `T01-000123` | A paid and delivered sale: lines as charged, split payments, stock out, all in one transaction |
| POS return | `PSR-` | Against a receipt; goods back at their cost, refund from the drawer (or off what a credit customer owes) |

- The till is a full-screen page at `/Sales/Pos`. The browser makes a **device id** once and keeps it; a manager links the device to a
  terminal. Calls use the normal login cookie, the `X-Pos-Device` header and, for POSTs, the anti-forgery token.
- **The device builds the whole sale** (prices, VAT per line, payments, its own receipt number and a client sale id) and sends it
  once. The server checks the arithmetic, keeps the prices and VAT as charged, and **flags** differences from its own rules instead
  of refusing them. Sending the same sale (or return) again returns the first result.
- Credit is only for a named customer, within the credit limit (Block or Warn, as for orders).
- X report (session so far) and Z report (closed, with the count) print at 80 mm from `/Sales/Pos/Report/{id}`. Receipts print from
  the till and can be reprinted from `/Sales/Pos/Receipt/{id}`.

API v1 (`/api/pos/v1`): `bootstrap`, `device/link`, `products?changedSince=`, `customers?changedSince=` (GET, POST), `vatcodes`,
`sessions/open`, `sessions/close`, `sessions/{id}/report`, `sales` (POST), `sales/lookup?receipt=`, `returns` (POST). Refusals are
400 `{ error }`; payment methods and item kinds are sent as text.

## Rules worth knowing

- **Maker-checker:** whoever prepared an order, return or credit note cannot approve it, unless they hold `Sales.Approval.Self`
  (no role gets it by default).
- **Credit check** (`CreditCheck`): runs when an order is approved and when the till sells on credit. It adds unpaid invoices, plus till credit still owed,
  less advances and unused credit notes, plus open orders not yet invoiced, plus the new order or sale. Beyond the customer's limit it either
  refuses or warns, by setting.
- **Negative stock** is allowed for deliveries and POS sales. When stock comes back in, Purchase & Inventory makes a cost
  correction, which Sales posts to cost of goods sold.
- **Stock dates:** stock and its cost are dated the server's date when the stock moves; the document keeps its own date.
- **Returns** come back at the cost the goods left with, and are credited at the original prices and VAT, shared by quantity.

## Accounting entries

Nothing is posted to the ledger by this module. **Send to Accounting** (`Sales.Posting.Manage`) creates draft vouchers that go
through Accounting's approval, period lock and posting. Sending is safe to repeat (idempotent by source module and key). A match
waits until Accounting has posted both documents.

| Event | Voucher | Source key |
|---|---|---|
| Delivery / its reversal | Journal: Dr cost of goods sold, Cr inventory (reversed) | `DN:{id}`, `DN-REV:{id}` |
| Negative-stock cost correction | Journal: cost of goods sold against inventory | `COR:{id}` |
| Sales invoice | Sales voucher: Dr customer, Cr income per account and VAT code, Cr VAT as charged | `INV:{id}` |
| Customer receipt / match to an invoice | Receipt: Dr cash/bank, Cr customer / match | `RCV:{id}`, `MATCH:{id}` |
| Credit note / use of the credit | Sales credit note voucher / match | `CN:{id}`, `CMATCH:{id}` |
| Return's goods back | Journal: Dr inventory, Cr cost of goods sold | `SR:{id}` |
| Closed POS session: cash sales | One sales voucher to the walk-in Accounting customer | `POSS:{session}` |
| … takings per method / match | Receipt into the method's account / match to `POSS` | `POSR:{session}:{method}`, `POSM:…` |
| … refunds / match | Credit note to the walk-in customer / match to `POSS` | `POSCN:{session}`, `POSMC:{session}` |
| … cost and count | Journals: cost of goods sold less returns; cash over/short | `POSCOGS:{session}`, `POSOS:{session}` |
| POS credit sale (each) | Invoice to the customer; paid parts as receipts, matched | `POSI:{sale}`, `POSIR:…`, `POSIM:…` |
| POS return of a credit sale | Credit note to the customer, matched to its invoice | `POSIC:{return}`, `POSICM:{return}` |

The voucher's state is read from Accounting when the posting screen is shown.

## Setting up

1. Apply migrations: `dotnet ef database update --project Erp.Infrastructure --startup-project Erp.Web`.
2. Start the app once. The seeder grants Admin the Sales and POS permissions, and adds the walk-in customer and terminal `T01` in
   the first warehouse.
3. In Accounting, make sure there are income, cost of goods sold, cash over/short and cash/bank accounts, an output VAT code with its
   ledger account, and a customer party to stand for walk-in sales.
4. Purchase & Inventory → posting settings: the inventory account. Set the products' kind, selling price, VAT code and barcode.
5. Sales → **Settings**: income, cost of goods sold and over/short accounts, default VAT code, discount limit, credit-limit action.
   Under Point of sale: the walk-in Accounting customer, the account for each payment method, and the receipt header and footer.
6. Open `/Sales/Pos` on the till, link the device to a terminal, and open a session.
7. Create a second user. With one user, nothing that needs approval can be approved.

## Permissions

Claims of type `permission`, one authorization policy each; every writing service checks them again.

| Area | Permissions |
|---|---|
| Customers and prices | `Sales.Customer.View`, `Sales.Customer.Manage`, `Sales.Price.Manage` |
| Quotations and orders | `Sales.Quotation.Manage`, `Sales.Order.View/Manage/Approve`, `Sales.Approval.Self`, `Sales.Discount`, `Sales.Vat.Override` |
| Deliveries, invoices, receipts, returns | `Sales.Delivery.Post`, `Sales.Invoice.Manage/Post`, `Sales.Receipt.Manage`, `Sales.Return.Manage` |
| Accounting and reports | `Sales.Posting.Manage`, `Sales.Report.View` |
| Till | `POS.Sell`, `POS.Session.Manage`, `POS.Return`, `POS.Discount`, `POS.Customer.Create`, `POS.Terminal.Manage` |

Only `Admin` is seeded (everything but `Sales.Approval.Self`); grant other roles by hand.

## Testing

```
dotnet test Erp.Modules.Sales.Tests
```

The rules are tested on the entities and the pure classes (`VatCalculator`, `SalesPostingBuilder`, the till voucher, the credit
calculator). Service tests run the real services, `UnitOfWork` and Purchase & Inventory's catalog and stock services on EF's
in-memory database, with fakes for Accounting. The in-memory database has no transactions, row versions, unique indexes or check
constraints, so rollback, concurrency and the duplicate guards are **not** covered; nor is the till's JavaScript.

## Not built

The till offline (designed in [`POS-Offline-Design.md`](POS-Offline-Design.md)), merging duplicate customers, price lists and
promotions, document printing (invoice / Mushak 6.3, credit note / 6.7), refunds of customer credit as money, undoing approved
returns, sales reports beyond the X/Z report. See the progress log for the full list.
