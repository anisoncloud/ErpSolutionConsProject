# Erp.Modules.PurchaseInventory

Buying and stock for the ERP: product catalog, requests for quotation, requisitions and purchase orders, goods receiving,
warehouses and stock, issues and adjustments, stock reports, supplier invoices, and the entries sent to Accounting.
Progress and known gaps: [`../Erp.Modules.PurchaseInventory-Progress.md`](../Erp.Modules.PurchaseInventory-Progress.md).

## Architecture

Follows the solution's modular-monolith convention (see the repository `CLAUDE.md`). Database schema: `pi`.

| Where | What |
|---|---|
| `Erp.Modules.PurchaseInventory` | Entities (with their rules), DTOs, services, UoW interface, EF configuration, permissions |
| `Erp.Infrastructure` | `UnitOfWork`, `AppDbContext`, migrations, `PurchaseInventorySeeder` |
| `Erp.Web/Areas/PurchaseInventory` | Controllers and Razor views |
| `Erp.Core/Contracts/Accounting` | `ISupplierQuery` and `IPurchaseAccountingGateway`, implemented by Accounting |
| `Erp.Modules.PurchaseInventory.Tests` | xUnit tests of the rules and the services |

The module never references Accounting. There is **one supplier master, in Accounting** (parties of kind Supplier); supplier
ids here are soft links with no foreign key. Both contracts are optional constructor arguments.

## The flow

```
Requisition --approve--> Purchase order --approve, send--> Goods receipt --inspect--> Post to stock
RFQ --quotations, award--^                                                              |
                                                                                        v
                                Supplier invoice (3-way match) --approve--> Send to Accounting (drafts)
Stock: issues, adjustments --> movements --> balances --> reports; their values are sent to Accounting too
```

| Document | Number | States |
|---|---|---|
| RFQ | `RFQ-` | Draft, Sent, Closed, Awarded, Cancelled |
| Requisition | `PR-` | Draft, Submitted, Approved, Ordered, Cancelled |
| Purchase order | `PO-` | Draft, Submitted, Approved, Sent, PartiallyReceived, Received, Closed, Cancelled |
| Goods receipt | `GRN-` | Draft, Inspected, Posted, Cancelled, Reversed |
| Stock issue | `ISS-` | Draft, Posted, Cancelled, Reversed |
| Stock adjustment | `ADJ-` | Draft, Submitted, Posted, Cancelled |
| Supplier invoice | `SI-` | Draft, Approved, Cancelled |

Numbers are gap-free per type and year, taken inside the saving transaction.

## Rules worth knowing

- **Maker-checker**: whoever prepared a requisition, order or adjustment cannot approve it, nor accept a price difference on
  their own invoice, unless they hold `PI.Approval.Self`. No role gets it by default.
- **Receiving**: only accepted quantities count on the order and in stock; nothing beyond the ordered quantity is accepted.
  Non-stocked products (services) count on the order and make no stock.
- **Valuation**: weighted average cost per product per warehouse. Negative stock is refused. Stock cannot leave on a date
  before the product's latest movement in that warehouse.
- **History**: stock movements and price history are only added to. A wrong posting is reversed, not edited. A product's unit
  and stocked flag are fixed once it has stock history.
- **Invoices**: bill posted receipts of one order, never more than accepted and not yet billed. A price further from the order
  price than the tolerance needs `PI.Invoice.ApproveMismatch`, another person and a reason. A billed receipt cannot be reversed.

## Accounting entries

Nothing is posted to the ledger by this module. It creates **draft** vouchers, which go through Accounting's approval and
posting. Sending is manual and safe to repeat (idempotent by source module and key).

| Event | Debit | Credit | Source key |
|---|---|---|---|
| Goods receipt | Inventory; non-stock expense | Goods received not invoiced (GRNI) | `GRN:{id}` |
| Receipt reversed | GRNI | Inventory; non-stock expense (value differences to price variance) | `GRN-REV:{id}` |
| Issue / reversal | Consumption / Inventory | Inventory / Consumption | `ISS:{id}`, `ISS-REV:{id}` |
| Adjustment | Inventory (gains), adjustment account (losses) | adjustment account (gains), Inventory (losses) | `ADJ:{id}` |
| Supplier invoice (Purchase voucher) | GRNI; price variance if billed above; VAT | Supplier, less any withholding | `SI:{id}` |
| Invoice below the received value (journal) | GRNI | Price variance | `SI-DIFF:{id}` |

The voucher's state is read from Accounting when a screen is shown; events are not used (they are not durable, and deleting a
draft raises none).

## Setting up

1. Apply migrations: `dotnet ef database update --project Erp.Infrastructure --startup-project Erp.Web`.
2. Start the app once: the seeder grants Admin the permissions and adds units, a `GENERAL` category and a `MAIN` warehouse.
3. In Accounting: load or create the chart of accounts; add a liability account for **goods received not invoiced** (the
   Bangladesh template has none) and, if wanted, a price-difference account; create a fiscal year, the suppliers, and any
   input VAT or withholding codes with their ledger accounts.
4. Purchase & Inventory → **Send to Accounting → Posting accounts**: choose the six accounts and the invoice price tolerance.
5. Create a second user. With one user, nothing that needs approval can be approved.

## Permissions

Claims of type `permission`, one authorization policy each; every writing service checks them again.

| Area | Permissions |
|---|---|
| Catalog | `PI.Product.View`, `PI.Product.Manage` |
| RFQ | `PI.Rfq.View`, `PI.Rfq.Manage`, `PI.Rfq.Award` |
| Requisitions and orders | `PI.Requisition.View/Manage/Approve`, `PI.Order.View/Manage/Approve`, `PI.Approval.Self` |
| Receiving and stock | `PI.Warehouse.Manage`, `PI.Receipt.View/Manage/Inspect/Post`, `PI.Stock.View` |
| Issues and adjustments | `PI.Issue.View/Manage/Post`, `PI.Adjustment.View/Manage/Approve` |
| Invoices and posting | `PI.Invoice.View/Manage/ApproveMismatch`, `PI.Posting.Manage` |

Only `Admin` is seeded; grant other roles by hand. Sending to Accounting also needs Accounting's voucher-create permission.

## Testing

```
dotnet test Erp.Modules.PurchaseInventory.Tests
```

Rules are tested on the entities and pure classes (`ComparisonBuilder`, `PostingBuilder`). Service tests
(`Tests/Services`) run the real services and `UnitOfWork` on EF's in-memory database, including posting through the real
Accounting services. The in-memory database has no transactions, row versions or unique indexes and translates no SQL, so
rollback, concurrency and queries against SQL Server are **not** covered.

## Not built

Bills without a goods receipt, returns to supplier and debit notes, partial or split RFQ awards, approval limits by amount,
transfers between warehouses, stock-count sheets, attachments, email, Excel export. See the progress log for the full list.
