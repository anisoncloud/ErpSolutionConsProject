# Erp.Modules.Sales - Progress Log

Built against `Erp.Modules.Sales-Development-Prompt.md` (read-only spec). After every step (a slice, a feature, a migration, a fix, tests), update this file in the same turn: add a dated entry at the top of the change log (what was done, files/migration names, commit hash once committed) and adjust the status table and known gaps. Do not edit the spec file.

## Status by slice

| # | Slice | Status |
|---|---|---|
| 1 | Skeleton, permissions, settings | Not started |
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

## Change log (newest first)

### 2026-12-07 (spec written)
- Agreed decisions recorded in `Erp.Modules.Sales-Development-Prompt.md`: one Sales module with POS inside; sales customer directory fed from CRM Company or direct/POS entry; one selling price per product; service items only at customer-specific prices (no fallback, no typed price); VAT code and `PriceIncludesVat` per product/price, POS inclusive and back office exclusive, per-line automatic VAT with invoice-level custom override; negative stock allowed for POS and deliveries; POS online now but offline-ready. No code yet.
- Same step: a "Sales module progress log" rule added to `CLAUDE.md`. Commit `e4058b7` (branch `sales-pos-spec`, from `purchase-inventory-stock`).
