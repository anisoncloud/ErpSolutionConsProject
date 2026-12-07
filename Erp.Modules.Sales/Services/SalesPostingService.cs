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
    /// Sales events that Accounting should know about, sent as draft journals (one per event, idempotent by its key) that still go through
    /// Accounting's approval and posting. The state is read live from Accounting, like Purchase &amp; Inventory's posting screen.
    /// </summary>
    public interface ISalesPostingService
    {
        bool Available { get; }
        Task<List<SalesPostingDto>> ListAsync(bool onlyNotSent);
        Task SendAsync(string key);
        /// <summary>Sends everything not sent yet. Returns how many were sent; stops at the first refusal.</summary>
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

        /// <summary>The accounts every journal needs.</summary>
        private record Accounts(string CostOfSales, string Inventory);

        private record Event(SalesPostingDto Row, Func<Accounts, List<SystemVoucherLine>> Lines);

        private async Task<List<Event>> EventsAsync()
        {
            var events = new List<Event>();
            void Add(string key, string description, string number, string controller, int? id, DateTime date, decimal amount, Func<Accounts, List<SystemVoucherLine>> lines)
            {
                if (amount == 0) return;   // nothing to post
                events.Add(new Event(new SalesPostingDto
                {
                    Key = key, Description = description, DocumentNumber = number, Controller = controller, DocumentId = id, Date = date, Amount = amount
                }, lines));
            }

            // ---- deliveries: cost of the goods that left, on the day the stock moved
            var deliveries = await _uow.Deliveries.Query().AsNoTracking().Include(d => d.Lines)
                .Where(d => !d.IsDeleted && (d.Status == DeliveryStatus.Posted || d.Status == DeliveryStatus.Reversed))
                .OrderByDescending(d => d.Id).Take(MaxDocuments).ToListAsync();
            foreach (var d in deliveries)
            {
                var cost = d.TotalCost;
                Add($"DN:{d.Id}", "Goods delivered (cost of sales)", d.Number, "Delivery", d.Id, d.StockDate ?? d.DeliveryDate, cost,
                    a => SalesPostingBuilder.CostOfSales(a.CostOfSales, a.Inventory, cost));
                if (d.Status == DeliveryStatus.Reversed)
                    Add($"DN-REV:{d.Id}", "Delivery reversed (cost of sales)", d.Number, "Delivery", d.Id, d.ReverseStockDate ?? d.DeliveryDate, cost,
                        a => SalesPostingBuilder.CostOfSales(a.CostOfSales, a.Inventory, -cost));
            }

            // ---- goods that arrived after being sold below zero: their real cost
            if (_stock is not null)
                foreach (var c in await _stock.ListCostCorrectionsAsync(MaxDocuments))
                {
                    var amount = c.Amount;
                    Add($"COR:{c.MovementId}", $"Cost correction, {c.ProductCode} sold below zero", c.ReferenceNumber, "", null, c.Date, Math.Abs(amount),
                        a => SalesPostingBuilder.CostOfSales(a.CostOfSales, a.Inventory, amount));
                }

            // Stable: a document's entry stays before its reversal on the same day.
            return events.OrderBy(e => e.Row.Date).ThenBy(e => e.Row.DocumentNumber).ToList();
        }

        private async Task<List<Event>> WithStatusAsync()
        {
            var events = await EventsAsync();
            if (_accounting is null) return events;
            var found = await _accounting.FindAsync(Module, events.Select(e => e.Row.Key).ToList());
            foreach (var e in events)
                if (found.TryGetValue(e.Row.Key, out var v))
                {
                    e.Row.VoucherId = v.VoucherId;
                    e.Row.VoucherStatus = v.Status;
                    e.Row.VoucherNo = v.VoucherNo;
                }
            return events;
        }

        public async Task<List<SalesPostingDto>> ListAsync(bool onlyNotSent) =>
            (await WithStatusAsync()).Select(e => e.Row).Where(r => !onlyNotSent || r.VoucherId is null).ToList();

        private void RequireManage()
        {
            if (!_user.HasPermission(SalesPermissions.PostingManage)) throw new SalesDomainException("You do not have permission to do this.");
        }

        private async Task<Accounts> RequireAccountsAsync()
        {
            var settings = await _uow.SalesSettings.Query().AsNoTracking().FirstOrDefaultAsync();
            if (settings is null || string.IsNullOrWhiteSpace(settings.CostOfSalesAccount))
                throw new SalesDomainException("Choose the Sales accounts in Sales settings first.");
            var inventory = _stock is null ? null : await _stock.InventoryAccountAsync();
            if (string.IsNullOrWhiteSpace(inventory))
                throw new SalesDomainException("Set the inventory account in Purchase & Inventory's posting settings first.");
            return new Accounts(settings.CostOfSalesAccount, inventory);
        }

        private async Task SendAsync(Event e, Accounts accounts)
        {
            try
            {
                await Gateway.CreateDraftJournalAsync(new SystemVoucherRequest(Module, e.Row.Key, e.Row.Date, e.Row.DocumentNumber,
                    $"{e.Row.Description} {e.Row.DocumentNumber}", e.Lines(accounts)));
            }
            catch (AccountingRejectedException ex) { throw new SalesDomainException($"{e.Row.DocumentNumber}: {ex.Message}"); }
        }

        public async Task SendAsync(string key)
        {
            RequireManage();
            var accounts = await RequireAccountsAsync();
            var e = (await EventsAsync()).FirstOrDefault(x => x.Row.Key == key) ?? throw new SalesDomainException("That entry was not found.");
            await SendAsync(e, accounts);
        }

        public async Task<int> SendAllAsync()
        {
            RequireManage();
            var accounts = await RequireAccountsAsync();
            var sent = 0;
            foreach (var e in (await WithStatusAsync()).Where(x => x.Row.VoucherId is null))
            {
                try { await SendAsync(e, accounts); }
                catch (SalesDomainException ex) { throw new SalesDomainException($"{sent} sent, then stopped. {ex.Message}"); }
                sent++;
            }
            return sent;
        }
    }
}
