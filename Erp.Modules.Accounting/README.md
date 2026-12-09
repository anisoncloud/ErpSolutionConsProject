# Erp.Modules.Accounting

Double-entry accounting for the ERP: chart of accounts, fiscal periods, vouchers with an approval workflow, a posting
engine, customers/suppliers (AR/AP), tax, bank reconciliation, financial reports, year-end closing and an audit trail.
Progress and known gaps: [`../Erp.Modules.Accounting-Progress.md`](../Erp.Modules.Accounting-Progress.md). Original brief:
[`../Erp.Modules.Accounting-Development-Prompt.md`](../Erp.Modules.Accounting-Development-Prompt.md).

## Architecture

Follows the solution's modular-monolith convention (see the repository `CLAUDE.md`), not the Clean Architecture/MediatR layout
the brief assumed.

| Where | What |
|---|---|
| `Erp.Modules.Accounting` | Entities (with their invariants), DTOs, services, repository interfaces, EF configuration |
| `Erp.Infrastructure` | Repository implementations, `UnitOfWork`, `AppDbContext`, migrations, `AccountingSeeder` |
| `Erp.Web/Areas/Accounting` | Controllers and Razor views |
| `Erp.Core/Contracts/Accounting` | What other modules may depend on: events and the integration service |
| `Erp.Modules.Accounting.Tests` | xUnit tests of the domain rules and pure logic |

Rules live in the entities and in small pure classes (`PartyVoucherRules`, `TaxCalculator`, `BankMatcher`, `BankReconciler`,
`YearEndClosing`, `ReportBuilder`), so they are tested without a database. Services orchestrate repositories and transactions.
Every service re-checks the permission it needs (`IAccountingUserContext.Require`), so a controller that forgets an attribute is
not a hole.

## Posting flow

```
Draft --submit--> PendingApproval --approve--> Approved --preview--> post --> Posted --reverse--> Reversed
                       |                                                          (mirror voucher is posted)
                       +--reject--> Rejected --edit--> Draft
```

1. **Draft**: the form is turned into voucher lines by a rules class (cash, party, tax) and validated. Always balanced, one-sided
   lines, at most 4 decimals. Editable only in Draft/Rejected.
2. **Submit / approve**: segregation of duties: the creator cannot approve their own voucher unless they hold `VoucherSelfApprove`.
   Every step is an `ApprovalRecord` and an audit row.
3. **Preview**: shows lines, totals, zero-difference check, the period and the number it will get, and every blocking problem,
   without changing anything.
4. **Post**: one transaction: period must allow posting, accounts must be postable, a gap-free number per type and fiscal year is
   taken (`VoucherSequence`, concurrency-checked), a `LedgerEntry` is written per line (never updated), party open items and
   allocations are applied. A concurrent posting fails cleanly and nothing is half-written.
5. **Reverse**: posts a mirror voucher dated as chosen and marks the original reversed. Closing vouchers cannot be reversed.

Reports read only posted ledger entries.

## Fiscal periods and year-end closing

Periods are Open, Soft-closed (privileged users only) or Hard-locked (nobody). Reopening needs `Accounting.Period.Reopen`, a reason, and
is audited. **Year-end closing** (`Accounting.Year.Close`, not granted to the Accountant role by default):

1. Preview shows the closing entry: every income and expense balance zeroed against the chosen retained-earnings account.
2. It refuses while earlier years are open, vouchers in the year are not posted, or the last period is hard-locked.
3. In one transaction it posts the closing voucher (type `YearEndClosing`, prefix `YC`), verifies that no balance-sheet balance other
   than retained earnings changed, hard-locks all periods and marks the year closed.
4. Balance-sheet balances carry forward by themselves (opening balances are computed from the ledger). Closing entries are flagged
   `IsClosing` and left out of the income statement so a closed year still shows its profit.

There is no screen to un-close a year.

## How other modules integrate

Depend on `Erp.Core.Contracts.Accounting` only.

**Propose a voucher** (idempotent, draft only):

```csharp
var result = await accounting.CreateDraftVoucherAsync(new SystemVoucherRequest(
    SourceModule: "Payroll", SourceKey: "2026-07",            // the pair makes the call idempotent
    Date: new DateTime(2026, 7, 31), Reference: "PAY-2026-07", Narration: "July salaries",
    Lines: new[] { new SystemVoucherLine("5-002", Debit: 500000, Credit: 0),
                   new SystemVoucherLine("1-2-1-001", Debit: 0, Credit: 500000) }));
// result.AlreadyExisted is true if the same SourceModule + SourceKey was sent before
```

The draft still goes through submit, approval, preview and posting; nothing bypasses them. Accounts are given by code; group,
inactive and control accounts are refused. The caller needs `Accounting.Voucher.Create`.

**Purchase and inventory entries**: `IPurchaseAccountingGateway` (used by `Erp.Modules.PurchaseInventory`) creates draft
journals and draft Purchase vouchers for a supplier, idempotent by source, and lists the accounts and purchase tax codes that
may be used.

**React to accounting facts**: implement `IAccountingEventHandler<TEvent>` and register it in DI. Events: `VoucherPosted`,
`VoucherReversed`, `PeriodLocked`, `FiscalYearClosed`. Handlers run in-process after the accounting transaction commits; a failing
handler is logged and cannot undo the posting, so make handlers idempotent. (Delivery is not durable: if the process dies between
commit and dispatch the event is lost. Use `SourceModule`/`SourceKey` and `FindAsync` to reconcile if that matters.)

## Tax (Bangladesh)

Tax codes (VAT, AIT, TDS, VDS) are data: rate, effective dates, ledger, rounding. Which taxes apply to which document is an
`ITaxPolicy` (`BangladeshTaxPolicy`), replaceable per jurisdiction. VAT is added to a sales/purchase document; AIT/TDS/VDS are deducted
from what the party owes or is owed. The rates and rules are **not authoritative: verify with an accountant and current NBR rules**.
The seed adds placeholder VAT codes only, unmapped to ledgers.

## Audit trail

Every business action writes an `AuditLog` row in the same transaction (who, when, IP, entity, action, before/after JSON,
correlation id). The services have no update/delete path, and migration `AddYearEndAndIntegration` adds an `INSTEAD OF UPDATE, DELETE`
trigger on `acc.AuditLog` that rejects changes from any connection. A user with database ownership could still drop the trigger; a hash
chain for tamper evidence is not implemented. The viewer (`Accounting.Audit.View`) filters, pages and exports CSV.

## Permissions

`Accounting.<Area>.<Action>` claims of type `permission`, one authorization policy each (`AccountingPermissions.All`). The seeder grants
Admin everything and Accountant everything except period reopen, voucher self-approval and year close. Assign others per role.

## Running and testing

```
dotnet test Erp.Modules.Accounting.Tests
dotnet ef database update --project Erp.Infrastructure --startup-project Erp.Web
```

The seeder creates the five root accounts, permission claims and placeholder tax codes. A new company can load the standard Bangladesh
chart from the Chart of Accounts screen (only while the chart is empty), then create a fiscal year.

## Assumptions and open questions

- Single company: `CompanyId` is carried everywhere but always null.
- Currency is BDT; the exchange-rate field exists, there is no multi-currency revaluation.
- Bangla names are stored (`NameBn`); screens are English only.
- Statement import is CSV; Excel needs another `IBankStatementParser`.
- Ledger entries before the first imported bank statement are assumed cleared in its opening balance.
- Not built: tax on receipts, payments and journals; Mushak-specific print formats; PDF/Excel export of reports; comparative periods;
  cash-flow statement; attachments; budgets; `AccountBalance` snapshot tables (reports aggregate the ledger with indexes).
- Tests cover domain rules and pure logic. There are no database-backed integration tests (posting transaction, parallel numbering);
  the schema uses SQL Server features, so those need a SQL Server test fixture.
