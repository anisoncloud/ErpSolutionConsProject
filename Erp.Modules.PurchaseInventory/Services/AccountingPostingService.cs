using Erp.Core.Contracts.Accounting;
using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Repositories;
using Erp.Modules.PurchaseInventory.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.PurchaseInventory.Services
{
    /// <summary>Account settings, and sending stock events to Accounting as draft journals.</summary>
    public interface IAccountingPostingService
    {
        bool Available { get; }
        Task<PostingSettingsDto> GetSettingsAsync();
        Task<IReadOnlyList<PostingAccountDto>> ListAccountsAsync();
        Task SaveSettingsAsync(PostingSettingsDto dto);
        /// <summary>The newest stock events with a value, with their state in Accounting.</summary>
        Task<List<StockPostingDto>> ListAsync(bool onlyNotSent);
        Task SendAsync(string key);
        /// <summary>Sends everything not sent yet. Returns how many were sent; stops at the first refusal.</summary>
        Task<int> SendAllAsync();
    }

    public class AccountingPostingService : IAccountingPostingService
    {
        public const string Module = "PurchaseInventory";
        private const int MaxDocuments = 500;

        private readonly IPurchaseInventoryUnitOfWork _uow;
        private readonly IPurchaseInventoryUserContext _user;
        private readonly IPurchaseAccountingGateway? _accounting;

        public AccountingPostingService(IPurchaseInventoryUnitOfWork uow, IPurchaseInventoryUserContext user, IPurchaseAccountingGateway? accounting = null)
        {
            _uow = uow;
            _user = user;
            _accounting = accounting;
        }

        public bool Available => _accounting is not null;

        private IPurchaseAccountingGateway Gateway => _accounting ?? throw new PiDomainException("Accounting is not available.");

        private void RequireManage()
        {
            if (!_user.HasPermission(PurchaseInventoryPermissions.PostingManage)) throw new PiDomainException("You do not have permission to do this.");
        }

        public async Task<PostingSettingsDto> GetSettingsAsync()
        {
            var s = await _uow.PostingSettings.Query().AsNoTracking().FirstOrDefaultAsync() ?? new PostingSettings();
            return new PostingSettingsDto
            {
                InventoryAccount = s.InventoryAccount, GrniAccount = s.GrniAccount, NonStockAccount = s.NonStockAccount,
                ConsumptionAccount = s.ConsumptionAccount, AdjustmentAccount = s.AdjustmentAccount,
                PriceVarianceAccount = s.PriceVarianceAccount, PriceTolerancePercent = s.PriceTolerancePercent
            };
        }

        public async Task<IReadOnlyList<PostingAccountDto>> ListAccountsAsync() =>
            _accounting is null ? Array.Empty<PostingAccountDto>() : await _accounting.ListPostingAccountsAsync();

        public async Task SaveSettingsAsync(PostingSettingsDto dto)
        {
            RequireManage();
            var settings = await _uow.PostingSettings.Query().FirstOrDefaultAsync();
            if (settings is null)
            {
                settings = new PostingSettings { CreatedBy = _user.UserName };
                await _uow.PostingSettings.AddAsync(settings);
            }
            settings.InventoryAccount = (dto.InventoryAccount ?? "").Trim();
            settings.GrniAccount = (dto.GrniAccount ?? "").Trim();
            settings.NonStockAccount = (dto.NonStockAccount ?? "").Trim();
            settings.ConsumptionAccount = (dto.ConsumptionAccount ?? "").Trim();
            settings.AdjustmentAccount = (dto.AdjustmentAccount ?? "").Trim();
            settings.PriceVarianceAccount = (dto.PriceVarianceAccount ?? "").Trim();
            settings.PriceTolerancePercent = dto.PriceTolerancePercent;
            settings.UpdatedBy = _user.UserName;
            settings.UpdatedAt = DateTime.UtcNow;
            settings.Validate();

            var known = (await Gateway.ListPostingAccountsAsync()).Select(a => a.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = new[] { settings.InventoryAccount, settings.GrniAccount, settings.NonStockAccount, settings.ConsumptionAccount, settings.AdjustmentAccount, settings.PriceVarianceAccount }
                .FirstOrDefault(c => !known.Contains(c));
            if (missing is not null) throw new PiDomainException($"The account '{missing}' cannot be posted to.");
            await _uow.SaveChangesAsync();
        }

        /// <summary>One event: how to describe it and, given the settings, its journal lines.</summary>
        private record Event(StockPostingDto Row, Func<PostingSettings, List<SystemVoucherLine>> Lines);

        private async Task<List<Event>> EventsAsync()
        {
            var events = new List<Event>();
            void Add(string key, string description, string number, string controller, int id, DateTime date, decimal amount, Func<PostingSettings, List<SystemVoucherLine>> lines)
            {
                if (amount == 0) return;   // nothing to post
                events.Add(new Event(new StockPostingDto
                {
                    Key = key, Description = description, DocumentNumber = number, Controller = controller, DocumentId = id, Date = date, Amount = amount
                }, lines));
            }

            // ---- goods receipts
            var receipts = await _uow.GoodsReceipts.Query().AsNoTracking().Include(r => r.Lines)
                .Where(r => !r.IsDeleted && (r.Status == GoodsReceiptStatus.Posted || r.Status == GoodsReceiptStatus.Reversed))
                .OrderByDescending(r => r.Id).Take(MaxDocuments).ToListAsync();
            var receiptIds = receipts.Select(r => r.Id).ToList();
            var moves = await _uow.StockMovements.Query().AsNoTracking()
                .Where(m => receiptIds.Contains(m.ReferenceId) && (m.Type == StockMovementType.Receipt || m.Type == StockMovementType.ReceiptReversal))
                .ToListAsync();
            foreach (var r in receipts)
            {
                var received = moves.Where(m => m.ReferenceId == r.Id && m.Type == StockMovementType.Receipt).ToList();
                var stock = received.Sum(m => m.Value);
                var stocked = received.Select(m => m.ProductId).ToHashSet();
                var other = r.Lines.Where(l => l.AcceptedQuantity > 0 && !stocked.Contains(l.ProductId))
                    .Sum(l => Math.Round(l.AcceptedQuantity * l.UnitCost, 2, MidpointRounding.AwayFromZero));
                Add($"GRN:{r.Id}", "Goods received", r.Number, "Receipt", r.Id, r.ReceiptDate, stock + other,
                    s => PostingBuilder.Receipt(s, stock, other));
                if (r.Status != GoodsReceiptStatus.Reversed) continue;
                var reversal = moves.Where(m => m.ReferenceId == r.Id && m.Type == StockMovementType.ReceiptReversal).ToList();
                var removed = -reversal.Sum(m => m.Value);
                var date = reversal.Count > 0 ? reversal[0].Date : r.UpdatedAt.ToLocalTime().Date;
                Add($"GRN-REV:{r.Id}", "Goods receipt reversed", r.Number, "Receipt", r.Id, date, stock + other,
                    s => PostingBuilder.ReceiptReversal(s, stock, removed, other));
            }

            // ---- issues
            var issues = await _uow.StockIssues.Query().AsNoTracking().Include(i => i.Lines)
                .Where(i => !i.IsDeleted && (i.Status == StockIssueStatus.Posted || i.Status == StockIssueStatus.Reversed))
                .OrderByDescending(i => i.Id).Take(MaxDocuments).ToListAsync();
            foreach (var i in issues)
            {
                var value = i.Lines.Sum(l => l.Value);
                Add($"ISS:{i.Id}", "Stock issued", i.Number, "Issue", i.Id, i.IssueDate, value, s => PostingBuilder.Issue(s, value));
                if (i.Status == StockIssueStatus.Reversed)
                    Add($"ISS-REV:{i.Id}", "Stock issue reversed", i.Number, "Issue", i.Id, i.UpdatedAt.ToLocalTime().Date, value, s => PostingBuilder.Issue(s, -value));
            }

            // ---- adjustments
            var adjustments = await _uow.StockAdjustments.Query().AsNoTracking().Include(a => a.Lines)
                .Where(a => !a.IsDeleted && a.Status == StockAdjustmentStatus.Posted)
                .OrderByDescending(a => a.Id).Take(MaxDocuments).ToListAsync();
            foreach (var a in adjustments)
            {
                var added = a.Lines.Where(l => l.Value > 0).Sum(l => l.Value);
                var removed = -a.Lines.Where(l => l.Value < 0).Sum(l => l.Value);
                // Gross, so that equal additions and removals are still listed; their journal may come out empty.
                if (added == removed) continue;
                Add($"ADJ:{a.Id}", "Stock adjusted", a.Number, "Adjustment", a.Id, a.AdjustmentDate, added - removed,
                    s => PostingBuilder.Adjustment(s, added, removed));
            }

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

        public async Task<List<StockPostingDto>> ListAsync(bool onlyNotSent) =>
            (await WithStatusAsync()).Select(e => e.Row).Where(r => !onlyNotSent || r.VoucherId is null).ToList();

        private async Task<PostingSettings> RequireSettingsAsync()
        {
            var settings = await _uow.PostingSettings.Query().AsNoTracking().FirstOrDefaultAsync()
                           ?? throw new PiDomainException("Choose the posting accounts first.");
            settings.Validate();
            return settings;
        }

        private async Task SendAsync(Event e, PostingSettings settings)
        {
            try
            {
                await Gateway.CreateDraftJournalAsync(new SystemVoucherRequest(Module, e.Row.Key, e.Row.Date, e.Row.DocumentNumber,
                    $"{e.Row.Description} {e.Row.DocumentNumber}", e.Lines(settings)));
            }
            catch (AccountingRejectedException ex) { throw new PiDomainException($"{e.Row.DocumentNumber}: {ex.Message}"); }
        }

        public async Task SendAsync(string key)
        {
            RequireManage();
            var settings = await RequireSettingsAsync();
            var e = (await EventsAsync()).FirstOrDefault(x => x.Row.Key == key) ?? throw new PiDomainException("That entry was not found.");
            await SendAsync(e, settings);
        }

        public async Task<int> SendAllAsync()
        {
            RequireManage();
            var settings = await RequireSettingsAsync();
            var sent = 0;
            foreach (var e in (await WithStatusAsync()).Where(x => x.Row.VoucherId is null))
            {
                try { await SendAsync(e, settings); }
                catch (PiDomainException ex) { throw new PiDomainException($"{sent} sent, then stopped. {ex.Message}"); }
                sent++;
            }
            return sent;
        }
    }
}
