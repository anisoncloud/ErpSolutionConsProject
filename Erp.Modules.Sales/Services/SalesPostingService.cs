using Erp.Core.Contracts.Accounting;
using Erp.Core.Contracts.Inventory;
using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Repositories;
using Erp.Modules.Sales.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Sales.Services
{
    /// <summary>
    /// Sales events that Accounting should know about, sent as drafts (one per event, idempotent by its key) that still go through
    /// Accounting's approval and posting: invoices as sales vouchers with VAT as charged, stock costs as journals. The state is read live from Accounting, like Purchase &amp; Inventory's posting screen.
    /// </summary>
    public interface ISalesPostingService
    {
        bool Available { get; }
        Task<List<SalesPostingDto>> ListAsync(bool onlyNotSent);
        Task SendAsync(string key);
        /// <summary>Sends everything not sent yet and not waiting. Returns how many were sent; stops at the first refusal.</summary>
        Task<int> SendAllAsync();
    }

    public class SalesPostingService : ISalesPostingService
    {
        public const string Module = "Sales";
        private const int MaxDocuments = 500;

        private readonly ISalesUnitOfWork _uow;
        private readonly ISalesUserContext _user;
        private readonly ISalesPostingGateway? _accounting;
        private readonly IStockService? _stock;

        public SalesPostingService(ISalesUnitOfWork uow, ISalesUserContext user, ISalesPostingGateway? accounting = null, IStockService? stock = null)
        {
            _uow = uow;
            _user = user;
            _accounting = accounting;
            _stock = stock;
        }

        public bool Available => _accounting is not null;

        private ISalesPostingGateway Gateway => _accounting ?? throw new SalesDomainException("Accounting is not available.");

        /// <summary>The accounts from Sales settings and Purchase &amp; Inventory; each entry checks the ones it needs.</summary>
        private record Accounts(string? CostOfSales, string? Inventory, string? ProductIncome, string? ServiceIncome)
        {
            public string Need(string? code, string what) =>
                string.IsNullOrWhiteSpace(code) ? throw new SalesDomainException(what) : code;
            public string Cogs => Need(CostOfSales, "Choose the cost-of-sales account in Sales settings first.");
            public string Stock => Need(Inventory, "Set the inventory account in Purchase & Inventory's posting settings first.");
        }

        /// <summary>
        /// An entry and how it is sent: a journal, a sales voucher with VAT as charged, a receipt, or a match. <see cref="DependsOn"/>: the
        /// source keys (with document numbers) Accounting must have posted first.
        /// </summary>
        private record Event(SalesPostingDto Row, Func<Accounts, Task> Send, IReadOnlyList<(string Key, string Number)>? DependsOn = null)
        {
            public bool IsMatch => DependsOn is not null;
        }

        private async Task<List<Event>> EventsAsync()
        {
            var events = new List<Event>();
            SalesPostingDto Row(string key, string description, string number, string controller, int? id, DateTime date, decimal amount) => new()
            {
                Key = key, Description = description, DocumentNumber = number, Controller = controller, DocumentId = id, Date = date, Amount = amount
            };
            void Add(string key, string description, string number, string controller, int? id, DateTime date, decimal amount, Func<Accounts, List<SystemVoucherLine>> lines)
            {
                if (amount == 0) return;   // nothing to post
                var row = Row(key, description, number, controller, id, date, amount);
                events.Add(new Event(row, a => Gateway.CreateDraftJournalAsync(new SystemVoucherRequest(Module, key, date, number, $"{description} {number}", lines(a)))));
            }

            // ---- invoices: receivable, income and VAT as charged
            var invoices = await _uow.SalesInvoices.Query().AsNoTracking().Include(i => i.Lines).Include(i => i.VatLines)
                .Where(i => !i.IsDeleted && i.Status == SalesInvoiceStatus.Posted)
                .OrderByDescending(i => i.Id).Take(MaxDocuments).ToListAsync();
            foreach (var i in invoices)
            {
                var row = Row($"INV:{i.Id}", "Sales invoice", i.Number, "Invoice", i.Id, i.DocumentDate, i.Total);
                events.Add(new Event(row, a => Gateway.CreateDraftSalesInvoiceAsync(InvoiceRequest(i, a))));
            }

            // ---- receipts: the money, unmatched; then each match once Accounting has posted the receipt and the invoice
            var receipts = await _uow.CustomerReceipts.Query().AsNoTracking().Include(r => r.Allocations)
                .Where(r => !r.IsDeleted && r.Status == CustomerReceiptStatus.Posted)
                .OrderByDescending(r => r.Id).Take(MaxDocuments).ToListAsync();
            var invoiceIds = receipts.SelectMany(r => r.Allocations).Select(a => a.SalesInvoiceId).Distinct().ToList();
            var invoiceNumbers = await _uow.SalesInvoices.Query().AsNoTracking().Where(i => invoiceIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Number);
            foreach (var r in receipts)
            {
                events.Add(new Event(Row($"RCV:{r.Id}", "Customer receipt", r.Number, "Receipt", r.Id, r.ReceiptDate, r.Amount),
                    _ => Gateway.CreateDraftCustomerReceiptAsync(ReceiptRequest(r))));
                foreach (var a in r.Allocations.Where(a => a.IsApplied))
                {
                    var invoiceNumber = invoiceNumbers.GetValueOrDefault(a.SalesInvoiceId, "?");
                    var request = new SalesMatchRequest(Module, $"MATCH:{a.Id}", $"RCV:{r.Id}", $"INV:{a.SalesInvoiceId}", a.Amount, a.AppliedOn ?? r.ReceiptDate);
                    events.Add(new Event(Row(request.SourceKey, $"Receipt matched to {invoiceNumber}", r.Number, "Receipt", r.Id, request.Date, a.Amount),
                        _ => Gateway.MatchAsync(request), new[] { (request.CreditSourceKey, r.Number), (request.InvoiceSourceKey, invoiceNumber) }));
                }
            }

            // ---- credit notes: the reverse of an invoice, VAT as credited; then each use of the credit against another invoice
            var notes = await _uow.CreditNotes.Query().AsNoTracking().Include(c => c.Lines).Include(c => c.VatLines).Include(c => c.Allocations)
                .Where(c => !c.IsDeleted && c.Status == CreditStatus.Approved)
                .OrderByDescending(c => c.Id).Take(MaxDocuments).ToListAsync();
            var usedIds = notes.SelectMany(c => c.Allocations).Select(a => a.SalesInvoiceId).Distinct().ToList();
            var usedNumbers = await _uow.SalesInvoices.Query().AsNoTracking().Where(i => usedIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Number);
            foreach (var c in notes)
            {
                events.Add(new Event(Row($"CN:{c.Id}", "Credit note", c.Number, "CreditNote", c.Id, c.NoteDate, c.Total),
                    a => Gateway.CreateDraftSalesCreditNoteAsync(CreditNoteRequest(c, a))));
                foreach (var u in c.Allocations)
                {
                    var invoiceNumber = usedNumbers.GetValueOrDefault(u.SalesInvoiceId, "?");
                    var request = new SalesMatchRequest(Module, $"CMATCH:{u.Id}", $"CN:{c.Id}", $"INV:{u.SalesInvoiceId}", u.Amount, u.AppliedOn);
                    events.Add(new Event(Row(request.SourceKey, $"Credit note used against {invoiceNumber}", c.Number, "CreditNote", c.Id, request.Date, u.Amount),
                        _ => Gateway.MatchAsync(request), new[] { (request.CreditSourceKey, c.Number), (request.InvoiceSourceKey, invoiceNumber) }));
                }
            }

            // ---- returns: the goods' cost back into inventory, on the day the stock moved
            var returns = await _uow.SalesReturns.Query().AsNoTracking().Include(r => r.Lines)
                .Where(r => !r.IsDeleted && r.Status == CreditStatus.Approved)
                .OrderByDescending(r => r.Id).Take(MaxDocuments).ToListAsync();
            foreach (var r in returns)
            {
                var cost = r.TotalCost;
                Add($"SR:{r.Id}", "Goods returned (cost of sales)", r.Number, "Return", r.Id, r.StockDate ?? r.ReturnDate, cost,
                    a => SalesPostingBuilder.CostOfSales(a.Cogs, a.Stock, -cost));
            }

            // ---- deliveries: cost of the goods that left, on the day the stock moved
            var deliveries = await _uow.Deliveries.Query().AsNoTracking().Include(d => d.Lines)
                .Where(d => !d.IsDeleted && (d.Status == DeliveryStatus.Posted || d.Status == DeliveryStatus.Reversed))
                .OrderByDescending(d => d.Id).Take(MaxDocuments).ToListAsync();
            foreach (var d in deliveries)
            {
                var cost = d.TotalCost;
                Add($"DN:{d.Id}", "Goods delivered (cost of sales)", d.Number, "Delivery", d.Id, d.StockDate ?? d.DeliveryDate, cost,
                    a => SalesPostingBuilder.CostOfSales(a.Cogs, a.Stock, cost));
                if (d.Status == DeliveryStatus.Reversed)
                    Add($"DN-REV:{d.Id}", "Delivery reversed (cost of sales)", d.Number, "Delivery", d.Id, d.ReverseStockDate ?? d.DeliveryDate, cost,
                        a => SalesPostingBuilder.CostOfSales(a.Cogs, a.Stock, -cost));
            }

            // ---- goods that arrived after being sold below zero: their real cost
            if (_stock is not null)
                foreach (var c in await _stock.ListCostCorrectionsAsync(MaxDocuments))
                {
                    var amount = c.Amount;
                    Add($"COR:{c.MovementId}", $"Cost correction, {c.ProductCode} sold below zero", c.ReferenceNumber, "", null, c.Date, Math.Abs(amount),
                        a => SalesPostingBuilder.CostOfSales(a.Cogs, a.Stock, amount));
                }

            // Stable: a document's entry stays before its reversal (and a receipt before its matches) on the same day.
            return events.OrderBy(e => e.Row.Date).ThenBy(e => e.IsMatch).ThenBy(e => e.Row.DocumentNumber).ToList();
        }

        private async Task<List<Event>> WithStatusAsync()
        {
            var events = await EventsAsync();
            if (_accounting is null) return events;
            var keys = events.Where(e => !e.IsMatch).Select(e => e.Row.Key)
                .Concat(events.Where(e => e.IsMatch).SelectMany(e => e.DependsOn!.Select(d => d.Key))).Distinct().ToList();
            var found = await _accounting.FindAsync(Module, keys);
            var matched = await _accounting.FindMatchesAsync(Module, events.Where(e => e.IsMatch).Select(e => e.Row.Key).ToList());
            foreach (var e in events)
            {
                if (e.IsMatch)
                {
                    e.Row.Matched = matched.Contains(e.Row.Key);
                    var waiting = e.DependsOn!.Where(d => !found.TryGetValue(d.Key, out var v) || v.Status != "Posted").Select(d => d.Number).ToList();
                    if (!e.Row.Matched && waiting.Count > 0) e.Row.WaitingFor = $"Accounting has not posted {string.Join(" and ", waiting)} yet";
                }
                else if (found.TryGetValue(e.Row.Key, out var v))
                {
                    e.Row.VoucherId = v.VoucherId;
                    e.Row.VoucherStatus = v.Status;
                    e.Row.VoucherNo = v.VoucherNo;
                }
            }
            return events;
        }

        public async Task<List<SalesPostingDto>> ListAsync(bool onlyNotSent) =>
            (await WithStatusAsync()).Select(e => e.Row).Where(r => !onlyNotSent || !r.Sent).ToList();

        private void RequireManage()
        {
            if (!_user.HasPermission(SalesPermissions.PostingManage)) throw new SalesDomainException("You do not have permission to do this.");
        }

        private async Task<Accounts> AccountsAsync()
        {
            var settings = await _uow.SalesSettings.Query().AsNoTracking().FirstOrDefaultAsync();
            var inventory = _stock is null ? null : await _stock.InventoryAccountAsync();
            return new Accounts(settings?.CostOfSalesAccount, inventory, settings?.ProductIncomeAccount, settings?.ServiceIncomeAccount);
        }

        /// <summary>
        /// Income per account and VAT code (goods to product income, services to service income) and the VAT the invoice charged per code.
        /// Lines that come to nothing (a 100% discount) are left out, with their code's VAT when that is nothing too.
        /// </summary>
        internal static SalesInvoiceVoucherRequest InvoiceRequest(SalesInvoice i, Func<Core.Contracts.Inventory.CatalogItemKind, string> incomeAccount)
        {
            if (i.AccountingPartyId is not int party)
                throw new SalesDomainException("The customer is not in Accounting yet. Post an order or invoice for them again once Accounting is available.");
            var lines = i.Lines.GroupBy(l => (Account: incomeAccount(l.Kind), l.VatCodeId))
                .Select(g => new SalesInvoiceVoucherLine(g.Key.Account, g.Sum(l => l.Net), g.Key.VatCodeId))
                .Where(l => l.NetAmount != 0).OrderBy(l => l.AccountCode).ThenBy(l => l.VatCodeId).ToList();
            var codes = lines.Select(l => l.VatCodeId).ToHashSet();
            var vat = i.VatLines.Where(v => codes.Contains(v.VatCodeId)).OrderBy(v => v.VatCodeId)
                .Select(v => new Core.Contracts.Accounting.SalesInvoiceVat(v.VatCodeId, v.Base, v.Amount, v.RatePercent)).ToList();
            if (i.VatLines.Where(v => !codes.Contains(v.VatCodeId)).Any(v => v.Amount != 0))
                throw new SalesDomainException("VAT is charged on lines that come to nothing. Cancel and re-issue the invoice.");
            return new SalesInvoiceVoucherRequest(Module, $"INV:{i.Id}", party, i.DocumentDate, i.DueDate, i.Number,
                $"Sales invoice {i.Number}", lines, vat);
        }

        internal static SalesReceiptVoucherRequest ReceiptRequest(CustomerReceipt r)
        {
            if (r.AccountingPartyId is not int party)
                throw new SalesDomainException("The customer is not in Accounting yet. Post an order or invoice for them again once Accounting is available.");
            var reference = string.IsNullOrWhiteSpace(r.Reference) ? r.Number : $"{r.Number} {r.Reference}";
            return new SalesReceiptVoucherRequest(Module, $"RCV:{r.Id}", party, r.ReceiptDate, r.CashAccountCode, r.Amount,
                reference.Length > 100 ? reference[..100] : reference, $"Customer receipt {r.Number} ({ReceiptText.Of(r.Method)})");
        }

        /// <summary>The reverse of an invoice: income per account and VAT code, and the VAT credited per code. Lines that come to nothing are left out.</summary>
        internal static SalesInvoiceVoucherRequest CreditNoteRequest(CreditNote c, Func<Core.Contracts.Inventory.CatalogItemKind, string> incomeAccount)
        {
            if (c.AccountingPartyId is not int party)
                throw new SalesDomainException("The customer is not in Accounting yet. Post an order or invoice for them again once Accounting is available.");
            var lines = c.Lines.GroupBy(l => (Account: incomeAccount(l.Kind), l.VatCodeId))
                .Select(g => new SalesInvoiceVoucherLine(g.Key.Account, g.Sum(l => l.Net), g.Key.VatCodeId))
                .Where(l => l.NetAmount != 0).OrderBy(l => l.AccountCode).ThenBy(l => l.VatCodeId).ToList();
            var codes = lines.Select(l => l.VatCodeId).ToHashSet();
            if (c.VatLines.Where(v => !codes.Contains(v.VatCodeId)).Any(v => v.Amount != 0))
                throw new SalesDomainException("VAT is credited on lines that come to nothing.");
            var vat = c.VatLines.Where(v => codes.Contains(v.VatCodeId)).OrderBy(v => v.VatCodeId)
                .Select(v => new Core.Contracts.Accounting.SalesInvoiceVat(v.VatCodeId, v.Base, v.Amount, v.RatePercent)).ToList();
            return new SalesInvoiceVoucherRequest(Module, $"CN:{c.Id}", party, c.NoteDate, c.NoteDate, c.Number, $"Credit note {c.Number}", lines, vat);
        }

        private static string Income(Accounts a, Core.Contracts.Inventory.CatalogItemKind kind) => kind == Core.Contracts.Inventory.CatalogItemKind.Service
            ? a.Need(a.ServiceIncome, "Choose the service income account in Sales settings first.")
            : a.Need(a.ProductIncome, "Choose the product income account in Sales settings first.");

        private static SalesInvoiceVoucherRequest CreditNoteRequest(CreditNote c, Accounts a) => CreditNoteRequest(c, kind => Income(a, kind));

        private static SalesInvoiceVoucherRequest InvoiceRequest(SalesInvoice i, Accounts a) =>
            InvoiceRequest(i, kind => kind == Core.Contracts.Inventory.CatalogItemKind.Service
                ? a.Need(a.ServiceIncome, "Choose the service income account in Sales settings first.")
                : a.Need(a.ProductIncome, "Choose the product income account in Sales settings first."));

        private static async Task SendAsync(Event e, Accounts accounts)
        {
            try { await e.Send(accounts); }
            catch (AccountingRejectedException ex) { throw new SalesDomainException($"{e.Row.DocumentNumber}: {ex.Message}"); }
            catch (SalesDomainException ex) { throw new SalesDomainException($"{e.Row.DocumentNumber}: {ex.Message}"); }
        }

        public async Task SendAsync(string key)
        {
            RequireManage();
            var accounts = await AccountsAsync();
            var e = (await EventsAsync()).FirstOrDefault(x => x.Row.Key == key) ?? throw new SalesDomainException("That entry was not found.");
            await SendAsync(e, accounts);
        }

        public async Task<int> SendAllAsync()
        {
            RequireManage();
            var accounts = await AccountsAsync();
            var sent = 0;
            // Matches still waiting for Accounting to post their receipt or invoice are left for a later run.
            foreach (var e in (await WithStatusAsync()).Where(x => !x.Row.Sent && x.Row.WaitingFor is null))
            {
                try { await SendAsync(e, accounts); }
                catch (SalesDomainException ex) { throw new SalesDomainException($"{sent} sent, then stopped. {ex.Message}"); }
                sent++;
            }
            return sent;
        }
    }
}
