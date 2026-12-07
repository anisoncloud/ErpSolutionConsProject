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
        private record Accounts(string? CostOfSales, string? Inventory, string? ProductIncome, string? ServiceIncome, SalesSettings? Settings = null)
        {
            public int WalkInParty => Settings?.PosWalkInPartyId ?? throw new SalesDomainException("Choose the till's walk-in customer in Sales settings first.");
            public string Till(PosPaymentMethod m) => Need(Settings?.PosAccount(m), $"Choose the account for {PosText.Of(m)} takings in Sales settings first.");
            public string OverShort => Need(Settings?.CashOverShortAccount, "Choose the cash over/short account in Sales settings first.");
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

            await TillEventsAsync(events, Row, Add);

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
            return new Accounts(settings?.CostOfSalesAccount, inventory, settings?.ProductIncomeAccount, settings?.ServiceIncomeAccount, settings);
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

        private static readonly PosPaymentMethod[] DrawerMethods = { PosPaymentMethod.Cash, PosPaymentMethod.Card, PosPaymentMethod.MobileWallet };

        private static DateTime LocalDate(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().Date;

        /// <summary>
        /// The till, per closed session (dated the day it closed): its cash sales as one sales voucher to the walk-in customer (VAT as charged,
        /// by code), the takings per payment method as receipts matched to it, its cash refunds as a credit note matched to it, the cost of goods
        /// sold less returned, and the cash over/short. Sales on credit go one by one to their customer (their paid part as matched receipts), and
        /// so do returns against them (a credit note matched to the sale).
        /// </summary>
        private async Task TillEventsAsync(List<Event> events, Func<string, string, string, string, int?, DateTime, decimal, SalesPostingDto> Row,
            Action<string, string, string, string, int?, DateTime, decimal, Func<Accounts, List<SystemVoucherLine>>> Add)
        {
            var sessions = await _uow.PosSessions.Query().AsNoTracking().Include(x => x.Counts)
                .Where(x => !x.IsDeleted && x.Status == PosSessionStatus.Closed).OrderByDescending(x => x.Id).Take(MaxDocuments).ToListAsync();
            if (sessions.Count == 0) return;
            var ids = sessions.Select(x => x.Id).ToList();
            var sales = await _uow.PosSales.Query().AsNoTracking().Include(x => x.Lines).Include(x => x.Payments)
                .Where(x => ids.Contains(x.PosSessionId) && !x.IsDeleted).ToListAsync();
            var returns = await _uow.PosReturns.Query().AsNoTracking().Include(x => x.Lines)
                .Where(x => ids.Contains(x.PosSessionId) && !x.IsDeleted).ToListAsync();
            var returnedIds = returns.Select(r => r.PosSaleId).Distinct().ToList();
            var saleNumbers = await _uow.PosSales.Query().AsNoTracking().Where(x => returnedIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Number);
            var creditCustomers = sales.Where(x => x.CreditAmount > 0).Select(x => x.CustomerId).Distinct().ToList();
            var terms = await _uow.Customers.Query().AsNoTracking().Where(c => creditCustomers.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.PaymentTermsDays);

            foreach (var s in sessions.OrderBy(x => x.Id))
            {
                var date = LocalDate(s.ClosedAt ?? s.OpenedAt);
                var mySales = sales.Where(x => x.PosSessionId == s.Id).ToList();
                var myReturns = returns.Where(x => x.PosSessionId == s.Id).ToList();
                var cashSales = mySales.Where(x => x.CreditAmount == 0).ToList();
                var cashReturns = myReturns.Where(x => x.RefundMethod != PosPaymentMethod.Credit).ToList();
                var invoiceKey = $"POSS:{s.Id}";
                var sold = cashSales.Sum(x => x.Total);
                var refunded = cashReturns.Sum(x => x.Total);
                var saleLines = cashSales.SelectMany(x => x.Lines).Select(l => new TillLine(l.Kind, l.VatCodeId, l.VatRatePercent, l.Net, l.Vat)).ToList();
                var returnLines = cashReturns.SelectMany(x => x.Lines).Select(l => new TillLine(l.Kind, l.VatCodeId, l.VatRatePercent, l.Net, l.Vat)).ToList();

                if (sold > 0)
                    events.Add(new Event(Row(invoiceKey, "Till cash sales", s.Number, "PosSession", s.Id, date, sold),
                        a => Gateway.CreateDraftSalesInvoiceAsync(TillDocument(invoiceKey, a.WalkInParty, date, date, s.Number, $"Till cash sales, session {s.Number}",
                            saleLines, kind => Income(a, kind)))));
                var creditKey = $"POSCN:{s.Id}";
                if (refunded > 0)
                    events.Add(new Event(Row(creditKey, "Till refunds (credit note)", s.Number, "PosSession", s.Id, date, refunded),
                        a => Gateway.CreateDraftSalesCreditNoteAsync(TillDocument(creditKey, a.WalkInParty, date, date, s.Number, $"Till refunds, session {s.Number}",
                            returnLines, kind => Income(a, kind)))));

                foreach (var m in DrawerMethods)
                {
                    var amount = cashSales.Sum(x => x.Takings(m)) - cashReturns.Where(r => r.RefundMethod == m).Sum(r => r.Total);
                    var key = $"POSR:{s.Id}:{m}";
                    if (amount < 0)
                    {
                        events.Add(new Event(Row(key, $"Till {PosText.Of(m)} takings", s.Number, "PosSession", s.Id, date, amount),
                            _ => throw new SalesDomainException($"{PosText.Of(m)} refunds are more than {PosText.Of(m)} takings in this session; enter the refund in Accounting by hand.")));
                        continue;
                    }
                    if (amount == 0) continue;
                    events.Add(new Event(Row(key, $"Till {PosText.Of(m)} takings", s.Number, "PosSession", s.Id, date, amount),
                        a => Gateway.CreateDraftCustomerReceiptAsync(new SalesReceiptVoucherRequest(Module, key, a.WalkInParty, date, a.Till(m), amount, s.Number,
                            $"Till {PosText.Of(m)} takings, session {s.Number}"))));
                    if (sold > 0)
                    {
                        var match = new SalesMatchRequest(Module, $"POSM:{s.Id}:{m}", key, invoiceKey, amount, date);
                        events.Add(new Event(Row(match.SourceKey, $"Till {PosText.Of(m)} takings matched", s.Number, "PosSession", s.Id, date, amount),
                            _ => Gateway.MatchAsync(match), new[] { (key, s.Number), (invoiceKey, s.Number) }));
                    }
                }
                if (refunded > 0 && sold > 0)
                {
                    var match = new SalesMatchRequest(Module, $"POSMC:{s.Id}", creditKey, invoiceKey, Math.Min(refunded, sold), date);
                    events.Add(new Event(Row(match.SourceKey, "Till refunds matched", s.Number, "PosSession", s.Id, date, match.Amount),
                        _ => Gateway.MatchAsync(match), new[] { (creditKey, s.Number), (invoiceKey, s.Number) }));
                }

                var cost = mySales.SelectMany(x => x.Lines).Where(l => l.Stocked).Sum(l => l.Cost) - myReturns.Sum(r => r.TotalCost);
                Add($"POSCOGS:{s.Id}", "Till cost of goods sold", s.Number, "PosSession", s.Id, date, cost, a => SalesPostingBuilder.CostOfSales(a.Cogs, a.Stock, cost));
                var counts = s.Counts.Where(c => c.Difference != 0).ToList();
                Add($"POSOS:{s.Id}", "Till cash over/short", s.Number, "PosSession", s.Id, date, counts.Sum(c => Math.Abs(c.Difference)),
                    a => SalesPostingBuilder.Lines(counts.SelectMany(c => new[] { (a.Till(c.Method), c.Difference), (a.OverShort, -c.Difference) }).ToArray()));

                // Sales on credit, one by one: an invoice to the customer, and what was paid at the till as receipts matched to it.
                foreach (var p in mySales.Where(x => x.CreditAmount > 0))
                {
                    var day = LocalDate(p.ReceivedAt);
                    var key = $"POSI:{p.Id}";
                    var lines = p.Lines.Select(l => new TillLine(l.Kind, l.VatCodeId, l.VatRatePercent, l.Net, l.Vat)).ToList();
                    var due = day.AddDays(terms.GetValueOrDefault(p.CustomerId));
                    events.Add(new Event(Row(key, "Till sale on credit", p.Number, "PosSale", p.Id, day, p.Total),
                        a => Gateway.CreateDraftSalesInvoiceAsync(TillDocument(key, Party(p.AccountingPartyId), day, due, p.Number, $"Till sale {p.Number} ({p.ReceiptNumber})",
                            lines, kind => Income(a, kind)))));
                    foreach (var m in DrawerMethods)
                    {
                        var amount = p.Takings(m);
                        if (amount <= 0) continue;
                        var receiptKey = $"POSIR:{p.Id}:{m}";
                        events.Add(new Event(Row(receiptKey, $"Till sale {PosText.Of(m)} part", p.Number, "PosSale", p.Id, day, amount),
                            a => Gateway.CreateDraftCustomerReceiptAsync(new SalesReceiptVoucherRequest(Module, receiptKey, Party(p.AccountingPartyId), day, a.Till(m), amount,
                                p.Number, $"Paid at the till, {p.Number}"))));
                        var match = new SalesMatchRequest(Module, $"POSIM:{p.Id}:{m}", receiptKey, key, amount, day);
                        events.Add(new Event(Row(match.SourceKey, $"Till sale {PosText.Of(m)} part matched", p.Number, "PosSale", p.Id, day, amount),
                            _ => Gateway.MatchAsync(match), new[] { (receiptKey, p.Number), (key, p.Number) }));
                    }
                }

                // Returns of sales on credit: a credit note to the customer, matched to the sale's invoice.
                foreach (var r in myReturns.Where(x => x.RefundMethod == PosPaymentMethod.Credit))
                {
                    var key = $"POSIC:{r.Id}";
                    var saleKey = $"POSI:{r.PosSaleId}";
                    var saleNumber = saleNumbers.GetValueOrDefault(r.PosSaleId, "?");
                    var lines = r.Lines.Select(l => new TillLine(l.Kind, l.VatCodeId, l.VatRatePercent, l.Net, l.Vat)).ToList();
                    events.Add(new Event(Row(key, $"Till return on credit ({saleNumber})", r.Number, "PosSale", r.PosSaleId, date, r.Total),
                        a => Gateway.CreateDraftSalesCreditNoteAsync(TillDocument(key, Party(r.AccountingPartyId), date, date, r.Number, $"Till return {r.Number} of {saleNumber}",
                            lines, kind => Income(a, kind)))));
                    var match = new SalesMatchRequest(Module, $"POSICM:{r.Id}", key, saleKey, r.Total, date);
                    events.Add(new Event(Row(match.SourceKey, $"Till return matched to {saleNumber}", r.Number, "PosSale", r.PosSaleId, date, r.Total),
                        _ => Gateway.MatchAsync(match), new[] { (key, r.Number), (saleKey, saleNumber) }));
                }
            }
        }

        private static int Party(int? party) =>
            party ?? throw new SalesDomainException("The customer is not in Accounting yet (the sale was made while Accounting was not available).");

        internal record TillLine(Core.Contracts.Inventory.CatalogItemKind Kind, int VatCodeId, decimal RatePercent, decimal Net, decimal Vat);

        /// <summary>
        /// A till sales voucher or credit note: income per account and VAT code, and the VAT per code as charged. When lines of one code were
        /// charged at different rates (flagged at the till), the rate sent is the effective one (VAT ÷ base).
        /// </summary>
        internal static SalesInvoiceVoucherRequest TillDocument(string key, int party, DateTime date, DateTime due, string number, string narration,
            IReadOnlyList<TillLine> lines, Func<Core.Contracts.Inventory.CatalogItemKind, string> incomeAccount)
        {
            var voucherLines = lines.GroupBy(l => (Account: incomeAccount(l.Kind), l.VatCodeId))
                .Select(g => new SalesInvoiceVoucherLine(g.Key.Account, g.Sum(l => l.Net), g.Key.VatCodeId))
                .Where(l => l.NetAmount != 0).OrderBy(l => l.AccountCode).ThenBy(l => l.VatCodeId).ToList();
            var codes = voucherLines.Select(l => l.VatCodeId).ToHashSet();
            if (lines.Where(l => !codes.Contains(l.VatCodeId)).Sum(l => l.Vat) != 0) throw new SalesDomainException("VAT is charged on lines that come to nothing.");
            var vat = lines.Where(l => codes.Contains(l.VatCodeId)).GroupBy(l => l.VatCodeId).OrderBy(g => g.Key).Select(g =>
            {
                var b = g.Sum(l => l.Net);
                var amount = g.Sum(l => l.Vat);
                var rates = g.Select(l => l.RatePercent).Distinct().ToList();
                var rate = rates.Count == 1 || b == 0 ? rates[0] : Math.Round(amount * 100 / b, 4, MidpointRounding.AwayFromZero);
                return new Core.Contracts.Accounting.SalesInvoiceVat(g.Key, b, amount, rate);
            }).ToList();
            return new SalesInvoiceVoucherRequest(Module, key, party, date, due, number, narration, voucherLines, vat);
        }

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
