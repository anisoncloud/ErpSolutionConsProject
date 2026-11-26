# Development Prompt: Erp.Modules.Accounting

## Role
You are a senior .NET architect and accounting-systems engineer. Build a new module, **Erp.Modules.Accounting**, inside the existing **ErpSolution**. First inspect the existing solution (module structure, base entities, multi-tenancy, auth/permissions, DI/module registration, naming and coding conventions, DB provider, UI stack) and **follow those conventions exactly**. Where this prompt conflicts with an existing convention, keep the convention and tell me. Do not invent a parallel architecture.

## Assumptions (verify against the codebase, then confirm in your plan)
- .NET modular monolith, one project/namespace per module, Clean Architecture layering (Domain / Application / Infrastructure / API / UI) as already used by other modules.
- EF Core with a relational DB; CQRS/MediatR or services, whichever the solution already uses.
- Base currency BDT; multi-currency fields are designed in but can be phased.
- Other modules (Sales, Purchase, Inventory, HR) integrate through published contracts/events, never by direct table access.

## Deliverable order
1. Short discovery summary and a **module plan** (folder structure, entities, phases). Stop for my approval before coding if anything is ambiguous.
2. Domain model + migrations.
3. Application services/handlers, validation, posting engine.
4. API endpoints + UI screens.
5. Reports.
6. Tests, seed data, documentation.

Work in vertical slices; keep the solution compiling and tests green after each slice.

---

## Core accounting rules (non-negotiable, enforced in the Domain layer, not only the UI)

1. **Double entry**: every journal has ≥ 2 lines; each line has either a debit or a credit amount (never both, never negative, never zero). Use `decimal(18,4)` (or the project's money type); no floating point.
2. **Balance rule**: `Sum(Debit) − Sum(Credit) == 0` is required to **save, submit, or post**. Unbalanced entries must be rejected by the domain aggregate, by application validation, and by a DB-level safeguard where practical. The UI shows a live "Difference" indicator and disables Save/Post while it is not zero.
3. **Post lifecycle**: `Draft → Pending Approval → Approved → Posted` (plus `Rejected` and `Reversed`). Posting requires a **mandatory preview step** (see below) and **an approval by a user other than the creator** (configurable maker–checker; a setting may allow self-approval below a threshold).
4. **Immutability**: posted entries are never edited or deleted. Corrections are made by **reversal entries** (auto-generated with swapped Dr/Cr, linked to the original) and a new entry.
5. **Posting accounts**: only leaf (non-group) accounts that are active can receive postings. Group/parent accounts only roll up balances.
6. **Fiscal period**: posting is allowed only into an **open** period. Posting date must fall inside an open fiscal period.
7. **Sequential, gap-free numbering** for posted vouchers per voucher type and fiscal year (e.g., `SV-2026-000123`), generated transactionally to avoid duplicates under concurrency.
8. Every posted line is derived data for reports: **all financial reports read only posted ledger entries.**

### Preview-before-post workflow
- A "Preview Posting" screen/endpoint shows, without persisting anything: voucher header, every line with account code + name, debit, credit, narration, cost center/party, **totals and zero-difference confirmation**, tax lines, the resulting **effect on account balances** (before → after), the period it will post to, and any warnings (e.g., posting to a bank account with insufficient balance, backdated entry).
- The approver sees the same preview and can Approve / Reject (reason required) / Send back.
- Post is a separate action available only on Approved vouchers, and it re-validates everything (balance, period open, accounts active) inside one DB transaction.

---

## 1. Chart of Accounts (CoA)

- Hierarchical tree (self-referencing `ParentId`), unlimited depth (recommend a configurable max, default 6).
- Five root pillars (seeded, non-deletable): **Assets, Liabilities, Equity, Income, Expenses**. Each account inherits `AccountType` and **normal balance** (Dr/Cr) from its root.
- Fields: `Id`, `Code`, `Name`, `NameBn` (optional Bangla name), `ParentId`, `AccountType`, `NormalBalance`, `IsGroup`, `IsPostingAllowed`, `IsActive`, `IsBankAccount`, `IsCashAccount`, `IsControlAccount` (AR/AP control, postable only by system), `CurrencyCode`, `OpeningBalance` + date, `TaxCodeId?`, audit fields.
- **Account code**: unique per tenant/company, hierarchical numeric scheme (e.g., `1` Assets → `1-1` Current Assets → `1-1-1` Cash & Bank → `1-1-1-003` Dutch-Bangla Bank). Provide a configurable code-generation policy (auto-suggest the next child code) and uniqueness validation. Codes cannot change after the account has postings.
- Example seed tree (BD-oriented): Assets → Current Assets → Cash & Bank → (Cash in Hand, Dutch-Bangla Bank, etc.), Accounts Receivable, Advance Income Tax (AIT), VAT Receivable (input VAT), Inventory; Liabilities → Accounts Payable, VAT Payable (output VAT), AIT/TDS Payable, VDS Payable; Equity; Income; Expenses. Provide a seed that is easy to replace per company.
- Rules: cannot delete an account with postings or children (soft-deactivate instead); cannot convert a posting account with transactions into a group; moving an account to a new parent must keep type consistency.
- UI: expandable tree view with search by code/name, create/edit/deactivate, import/export (Excel/CSV).

## 2. Voucher / Journal Engine

One generic `Voucher` aggregate (header + lines) with a `VoucherType` and type-specific entry screens/validation:

| Type | Purpose | Typical posting |
|---|---|---|
| Sales | Customer invoice | Dr AR (customer) / Cr Sales Income + Cr VAT Payable |
| Purchase | Supplier bill | Dr Expense/Inventory + Dr input VAT / Cr AP (supplier) (− AIT/VDS payable if applicable) |
| Receipt | Money received | Dr Cash/Bank / Cr AR or Income; supports allocation against invoices |
| Payment | Money paid | Dr AP or Expense / Cr Cash/Bank; supports allocation against bills |
| Contra | Cash↔Bank, Bank↔Bank transfers | Dr one cash/bank / Cr another cash/bank only |
| Journal (JV) | Non-cash adjustments, accruals, corrections, opening balances | Free-form balanced lines |

- Header: voucher no., type, date, posting period, reference, narration, currency/rate, status, attachments, created/approved/posted by/at.
- Lines: account, party (customer/supplier), debit, credit, line narration, cost center / project (optional), tax code, due date (for AR/AP).
- Type-specific guards (e.g., Contra accepts only cash/bank accounts; Receipt/Payment require a cash/bank line; Sales/Purchase require a party).
- Operations: create draft, edit draft, clone, submit, approve/reject, preview, post, reverse, attach files, print/PDF.
- **Integration**: Sales/Purchase/other modules publish events/commands; Accounting creates vouchers (auto-generated, still subject to the same rules, with a configurable "auto-post vs. require approval" policy). Idempotent by source document id.

## 3. Accounts Receivable & Payable

- Customer and Supplier profiles (link to existing party/master data if present): code, name, contact, TIN/BIN, credit limit, payment terms, default control account, tax defaults.
- Open-item management: invoices/bills with `DueDate`, `OriginalAmount`, `AllocatedAmount`, `OutstandingAmount`, status (Open / Partially Paid / Paid / Overdue).
- **Partial payments & allocations**: a receipt/payment can be allocated across multiple invoices/bills, and one invoice can receive multiple payments. Support advance payments (unallocated credit) and credit/debit notes.
- **Aging reports** (customer and supplier): buckets Current, 1–30, 31–60, 61–90, 90+ (configurable), as-of date, drill-down to documents; party statements and outstanding lists.
- AR/AP subledger totals must reconcile with their control accounts in the GL; add a reconciliation check report.

## 4. Tax & Compliance (Bangladesh)

- Configurable **Tax Codes** (rate, type, effective dates, payable/receivable ledger mappings, rounding rule). Do not hard-code rates.
- Support: **VAT / Mushak** (standard and reduced/zero/exempt rates; output VAT payable, input VAT receivable), **AIT** (advance income tax, receivable) and **TDS/VDS deductions** (payable ledgers) on purchases and payments, with rate-by-category tables.
- Auto-generate tax lines on Sales/Purchase/Payment vouchers; show them in the preview; each tax line posts to its mapped ledger, and totals must still balance.
- Reports: VAT summary (output vs. input, net payable), Mushak-style purchase/sales register data export (Mushak 6.1/6.2/6.3-style columns where applicable, mark as "data for return preparation, verify against current NBR rules"), AIT/TDS/VDS deduction register, tax payable ledger.
- Tax-payment vouchers (treasury challan) that clear the payable ledgers.
- Keep BD-specific rules in a pluggable **TaxPolicy** so other jurisdictions can be added later. **Flag every assumption about current NBR rates/forms for human/accountant verification; do not present them as authoritative.**

## 5. Bank Reconciliation

- Bank accounts linked to CoA bank ledgers (account no., bank, branch, currency).
- Import bank statements (CSV/Excel; design a parser interface for other formats).
- Matching engine: auto-match by amount + date window + reference/cheque no.; manual match, split/merge match; create adjustment vouchers directly from unmatched statement lines (bank charges, interest, excise duty).
- Track **cheque status**: issued, cleared, uncleared/outstanding, bounced, with post-dated cheques.
- Reconciliation statement: GL balance, + deposits in transit, − outstanding cheques, ± adjustments = bank statement balance, with a zero-difference check before the reconciliation can be marked complete/locked.

## 6. Real-Time Financial Reports

All derived from posted entries only, with filters for period/date range, company/branch, cost center, and comparative columns:
- **General Ledger** (account-wise, opening/running/closing balance, drill-down to voucher).
- **Trial Balance** (opening, period Dr/Cr, closing; verify total Dr = total Cr).
- **Profit & Loss** (Income Statement) with grouping from the CoA tree.
- **Balance Sheet** (Assets = Liabilities + Equity check; current-period profit rolled into equity).
- **Cash Flow Statement** (indirect method, driven by account/cash-flow-category mapping; direct method optional).
- Also: day book, cash book, bank book, voucher register.
- Performance: use indexed ledger tables/materialized balances (e.g., per account per period) updated at posting time, or indexed queries with caching; reports must remain fast with millions of lines. Export to PDF/Excel.

## 7. Audit Trail & Fiscal Period Lock

- **Fiscal years and periods** (monthly): statuses Open / Soft-Closed / Hard-Locked. Soft-close restricts posting to privileged users; hard-lock blocks all posting, reversal, and edits. Reopening requires a special permission, a reason, and is itself audited.
- Year-end closing process: generate closing entries (income/expense → retained earnings), carry forward balances to the new year, verify prior-year balances unchanged.
- **Audit log** (append-only; no update/delete APIs; protected at the DB level with permissions or triggers): who, when, IP/device, entity, action (create/update/delete/approve/reject/post/reverse/lock/unlock/login failures where relevant), **before/after values**, correlation id. Optionally add a hash chain per record for tamper evidence.
- Soft delete only for drafts; deletions of any kind are logged.
- Audit viewer with filters and export.

## Security & permissions
Granular permissions per action (view/create/edit/approve/post/reverse/lock/reopen/manage CoA/manage tax/reconcile/view reports) using the solution's existing authorization system. Enforce segregation of duties (creator ≠ approver by default). Multi-tenant/company isolation on every query.

## Data & technical requirements
- Entities/tables to include at minimum: `Account`, `FiscalYear`, `FiscalPeriod`, `Voucher`, `VoucherLine`, `VoucherSequence`, `LedgerEntry` (immutable posted lines), `AccountBalance` (period snapshots), `Party`/`Customer`/`Supplier` links, `OpenItem`, `Allocation`, `TaxCode`, `BankAccount`, `BankStatement`, `BankStatementLine`, `Reconciliation`, `AuditLog`, `ApprovalRecord`, `Attachment`.
- Concurrency: optimistic concurrency tokens; posting in a single transaction with sequence generation.
- Validation with the solution's existing validation library; consistent error responses; localization-ready (English/Bangla), BDT formatting.
- Idempotent APIs for system-generated vouchers; domain events for `VoucherPosted`, `VoucherReversed`, `PeriodLocked`.
- Seed data: CoA template, voucher types, tax codes (marked "verify"), current fiscal year, roles/permissions.

## Testing & quality
- Unit tests for domain invariants: balance rule, one-sided lines, posting to group accounts, closed periods, reversal, immutability, approval rules, numbering.
- Integration tests for the posting transaction, concurrency (parallel numbering), allocation math, reconciliation, tax line generation.
- Report tests: trial balance Dr = Cr, balance sheet equation, subledger = control account.
- Property-based or randomized tests for balance-preserving posting where practical.

## Output expectations
- Explain key design decisions briefly; list assumptions and open questions at the end.
- Provide migration scripts, seed scripts, and a short module README (architecture, posting flow, how other modules integrate).
- Do not skip the preview/approval flow or the zero-difference rule for any voucher type, including system-generated ones.
