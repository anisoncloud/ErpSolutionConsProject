# POS offline: design note

How the till will keep selling without the server, and catch up when it is back. **Not built.** It is written so the work can start
without redesigning what exists. See [`README.md`](README.md) for the till as it is now.

## 1. What is already in place

The till was built to the offline-ready rules (spec section 5), so offline changes **where data is kept and when it is sent**, not
what is sent.

| Rule | Where it is today |
|---|---|
| The device builds the whole sale and sends it in one call | `pos-till.js` `buildSale()`; `POST /api/pos/v1/sales` (`PosService.SubmitSaleAsync`) |
| Ids made on the device, sending twice is safe | `PosSale.ClientSaleId`, `PosReturn.ClientReturnId`, `Customer.ClientId`; unique indexes; the first result is returned again |
| A receipt number made on the device, plus the server's official number | `T01-000123` (`PosTerminal.OwnsReceiptNumber`, unique per terminal) and `POS-YYYY-0001` |
| Prices and VAT kept as charged; differences are flagged, not refused | `PosService.AddLinesAsync`, `PosSaleLine.PriceNote`, `PosSale.NeedsReview` |
| A versioned JSON API apart from the pages | `api/pos/v1` (`PosApiController`) |
| "Changed since" downloads | `products` and `customers` with `changedSince`, `take`, `nextSince`, `more` |
| Screens never call `fetch` | `posApi` in `pos-api.js` is the only code that talks to the server |
| The device's sale time apart from the server's receive time | `PosSale.SoldAt` / `ReceivedAt`; stock dated the server's date |
| A sale that was not confirmed is sent again with the same id | `localStorage` key `erp.pos.pending.{terminal}` in `pos-till.js` |

## 2. The parts to add

```
 till page (pos-till.js)            unchanged screens
        |
     posApi  ── online ──> api/pos/v1          (as now)
        |
        └─ offline ─> local store (IndexedDB) ─> outbox ─> sync worker ─> api/pos/v1 (same endpoints, same ids)
 service worker: keeps the till page, scripts and styles so the page opens with no connection
```

1. **Service worker** (`/pos-sw.js`, scope `/Sales/Pos`): pre-caches the till page, `pos-api.js`, `pos-till.js`, Bootstrap and the
   slip styles, and serves them cache-first. API calls are never cached by it; `posApi` decides.
2. **Local store** (IndexedDB database `erp-pos`, versioned):

   | Store | Key | Holds |
   |---|---|---|
   | `products`, `customers`, `vatCodes` | id | The downloaded master data |
   | `meta` | name | Bootstrap snapshot (terminal, session, settings, permissions, receipt header/footer), sync cursors, receipt counter |
   | `outbox` | client id | Everything waiting to go up, in order: customers, session open, sales, returns, session close |
   | `sales`, `returns` | client id | This device's recent documents (default 14 days), for reprints, returns and the X report |
   | `rejected` | client id | What the server refused, with its message, until a manager clears it |

3. **`posApi` with two back ends.** Online, it calls the server as it does now and writes what comes back into the local store.
   Offline (no network, a timeout, or a 5xx), the writes (`addCustomer`, `openSession`, `submitSale`, `submitReturn`,
   `closeSession`) go into the outbox and return a **provisional** result built on the device: the receipt number, no official number,
   `pending: true`. The reads (`products`, `customers`, `findSale`, `report`) answer from the local store. The screens keep their
   calls and only learn to show "pending".
4. **Sync worker** (in the page, plus Background Sync where the browser has it). It sends the outbox **one item at a time, in
   order**, with the same client ids, and stops at the first network failure. Every endpoint already returns the first result
   when it gets the same id again, so a resend after a lost answer is safe. When an item is accepted, the device stores its official
   number and removes it from the outbox. When the server refuses an item (400), it moves to `rejected` and the rest carry on; the
   till shows a banner and the back office lists it (section 5).

## 3. Server changes needed

| Change | Why |
|---|---|
| **Device credentials:** linking a device issues a long-lived device token (stored hashed on `PosTerminal`), sent as `Authorization: Device …`; cashiers sign in on the till with a PIN, checked on the device against PIN hashes downloaded for that terminal's users | The login cookie expires and cannot be renewed offline. The device id alone is not a secret (a known gap today) |
| **Sessions opened on the device:** `PosSession.ClientSessionId` (unique); `sessions/open` accepts it with the device's open time; sales may name the session by its client id | A session must be openable offline, and sales made in it must find it at sync |
| **Batch endpoint** `POST sync/batch` (optional) taking outbox items in order, each answered on its own | Fewer round trips after a long outage; the single endpoints stay |
| **Refused-items log** `sales.PosSyncRejection` (client id, kind, body, message, device, time, cleared by) | A refused offline sale is money already taken: it must not vanish |
| **Cursor tie-break:** `changedSince` takes `(changedAt, id)`, and deletions come down as tombstones (`isDeleted`) | Today items changed in the same instant can be skipped across a page boundary, and deleted customers are just left out |
| **Prices and VAT codes changed since:** VAT codes and settings carry `ChangedAt` | So the device only downloads what changed |
| **Stock date of an offline sale:** keep the server's date (as now). An option to use the device's date can follow if accountants ask for it | Purchase & Inventory refuses stock leaving before the latest movement, so a backdated sale could be refused |

## 4. Rules while offline

- **Selling:** the device checks the same things as the server where it can: price and VAT from its copy, the discount limit, payments
  covering the total. What it cannot check (a price changed since the last download) the server flags at sync, as now.
- **Credit:** only for customers already on the device. The device keeps each customer's **available credit** from the last sync, as
  the server's credit check worked it out, and lowers it with each offline credit sale. The server checks again at sync, and **always
  flags rather than refuses** a sale made offline (`SoldAt` well before `ReceivedAt`), because the goods are already gone.
- **Returns:** against receipts in this device's local store only (its own recent sales). A return of another terminal's sale needs
  the connection. Refund limits come from the local copy; the server re-checks at sync, and a return refused there goes to
  `rejected` for a manager.
- **Sessions:** open and close work offline. The blind count is taken as usual. The Z report printed offline is marked
  **provisional**, and the final one comes from the server once everything is synced. Accounting only ever posts closed sessions
  whose items have all arrived: a session cannot be posted while its device still has items for it in the outbox. This needs the
  close message to carry the number of sales and returns the device made.
- **Receipt numbers** stay per device per terminal, which is why the rule stays one device per terminal. The official `POS-` number is
  given at sync, and the receipt shows it only on a reprint.
- **How long offline:** the device shows how old its data is. After a set time (setting, default 24 hours) it keeps selling but
  warns, and refuses credit sales.

## 5. Duplicate customers and merging them

Offline quick-add makes duplicates certain: two tills, or the same till twice, add the same person before either syncs. Today the
phone check only warns, and only online.

**Prevention:** the device checks the phone (digits only, see the known gap about `+880…` against `0…`) against its local customers
before adding. At sync, the server still accepts the new customer (it is already on a sale) but marks it **possible duplicate**
when another active customer has the same phone key.

**Merge tool** (back office, new permission `Sales.Customer.Merge`):

1. A **duplicates list** groups active customers by phone key, and by the same name. The user picks the customer to keep (the
   **survivor**) and the ones to merge into it.
2. In one transaction, every reference moves to the survivor: quotations, orders, deliveries, invoices, receipts, returns, credit
   notes, customer prices, POS sales and returns, and contacts (dropping exact duplicates). The merged customer becomes inactive, with
   `MergedIntoId` and who merged it and when.
3. **Client ids keep working:** the merged customer keeps its `ClientId`. When a device later sends a sale naming it (still in
   an outbox somewhere), the server follows `MergedIntoId` to the survivor.
4. **Devices learn of it:** the merged customer comes down in "changed since" as inactive with `mergedIntoId`, and the device
   points its local sales and outbox at the survivor.
5. **Accounting:**
   - If only one of them has an Accounting party, the survivor gets that party.
   - If neither has one, nothing is needed.
   - If both have parties, the merge needs an Accounting contract to move one party's open items and history to the other
     (`ISalesCustomerPartyService.MergeAsync`, owned by Accounting). Until that exists, such merges are refused with a clear message.
   - The CRM link: the survivor keeps its own. If only the merged customer had one, the survivor takes it.
6. **Credit check and reports** read the survivor only from then on. Documents keep the customer name they were printed with.

A merge cannot be undone. The list of what moved is kept on the merged customer, so a mistake can be put right by hand.

## 6. Order of work

1. Tie-break cursors and tombstones, `ChangedAt` on VAT codes and settings (server only; the till stays online).
2. Device token and cashier PIN; sessions with a client id; the refused-items log and its back-office screen.
3. IndexedDB store and the online `posApi` writing through to it; the service worker. The till still needs the connection, but
   opens and reprints from the local copy.
4. The outbox, the offline back end and the sync worker; provisional receipts and Z report; the "pending" banner.
5. Duplicate marking at sync, then the merge tool (and Accounting's party merge).

## 7. How it will be tested

- **Server:** the existing idempotency tests, extended to batches sent out of order, twice, or after a merge; a session not posted
  while items are missing; refused items logged.
- **Device:** sync worker tests with a fake `fetch` (lost answers, a 400 in the middle, restarts in mid-sync). A manual checklist with
  the browser offline (DevTools) and two tills adding the same customer.
- **Recovery drills:** a device wiped before syncing (what is lost and how a manager sees it), and the clock set wrong on a device.
