using Erp.Core.Contracts.Accounting;
using Erp.Core.Contracts.Construction;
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
        private readonly ISupplierPartyService? _supplierParties;
        private readonly IProjectLookup? _projects;

        public AccountingPostingService(IPurchaseInventoryUnitOfWork uow, IPurchaseInventoryUserContext user, IPurchaseAccountingGateway? accounting = null,
            ISupplierPartyService? supplierParties = null, IProjectLookup? projects = null)
        {
            _uow = uow;
            _user = user;
            _accounting = accounting;
            _supplierParties = supplierParties;
            _projects = projects;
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
                PriceVarianceAccount = s.PriceVarianceAccount, PriceTolerancePercent = s.PriceTolerancePercent, PrepaidGoodsAccount = s.PrepaidGoodsAccount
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
            settings.PrepaidGoodsAccount = string.IsNullOrWhiteSpace(dto.PrepaidGoodsAccount) ? null : dto.PrepaidGoodsAccount.Trim();
            settings.UpdatedBy = _user.UserName;
            settings.UpdatedAt = DateTime.UtcNow;
            settings.Validate();

            var known = (await Gateway.ListPostingAccountsAsync()).Select(a => a.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = new[] { settings.InventoryAccount, settings.GrniAccount, settings.NonStockAccount, settings.ConsumptionAccount, settings.AdjustmentAccount, settings.PriceVarianceAccount,
                    settings.PrepaidGoodsAccount ?? settings.InventoryAccount }
                .FirstOrDefault(c => !known.Contains(c));
            if (missing is not null) throw new PiDomainException($"The account '{missing}' cannot be posted to.");
            await _uow.SaveChangesAsync();
        }

        /// <summary>
        /// One event: how to describe it and, given the settings, its journal lines; or, for a purchase on credit, the debit lines
        /// of a purchase voucher against <see cref="SupplierId"/>. <see cref="OnlyIfSent"/>: listed only once it has a voucher
        /// (a document reversed before it was sent needs none).
        /// </summary>
        private record Event(StockPostingDto Row, Func<PostingSettings, List<SystemVoucherLine>> Lines,
            Func<PostingSettings, List<PurchaseVoucherLine>>? Purchase = null, int? SupplierId = null, bool OnlyIfSent = false);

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

            // The project code is the cost center: by the document's project, else by its site store.
            var (byProject, byStore) = await ProjectStores.CodesAsync(_projects);
            string? CostCenter(int? projectId, int warehouseId) =>
                projectId is int pid && byProject.TryGetValue(pid, out var code) ? code : byStore.GetValueOrDefault(warehouseId);

            // ---- goods receipts
            var receipts = await _uow.GoodsReceipts.Query().AsNoTracking().Include(r => r.Lines)
                .Where(r => !r.IsDeleted && (r.Status == GoodsReceiptStatus.Posted || r.Status == GoodsReceiptStatus.Reversed))
                .OrderByDescending(r => r.Id).Take(MaxDocuments).ToListAsync();
            var receiptIds = receipts.Select(r => r.Id).ToList();
            var moves = await _uow.StockMovements.Query().AsNoTracking()
                .Where(m => receiptIds.Contains(m.ReferenceId) && (m.Type == StockMovementType.Receipt || m.Type == StockMovementType.ReceiptReversal))
                .ToListAsync();
            // Receipts of an order billed in full before delivery clear "goods paid for, not received" instead of received-not-invoiced.
            var receiptOrderIds = receipts.Select(r => r.OrderId).Distinct().ToList();
            var billedUpfront = (await _uow.PurchaseOrders.Query().AsNoTracking()
                .Where(o => receiptOrderIds.Contains(o.Id) && o.UpfrontBillNo != null).Select(o => o.Id).ToListAsync()).ToHashSet();
            foreach (var r in receipts)
            {
                var upfront = billedUpfront.Contains(r.OrderId);
                var received = moves.Where(m => m.ReferenceId == r.Id && m.Type == StockMovementType.Receipt).ToList();
                var stock = received.Sum(m => m.Value);
                var stocked = received.Select(m => m.ProductId).ToHashSet();
                var other = r.Lines.Where(l => l.AcceptedQuantity > 0 && !stocked.Contains(l.ProductId))
                    .Sum(l => Math.Round(l.AcceptedQuantity * l.UnitCost, 2, MidpointRounding.AwayFromZero));
                var receiptCc = CostCenter(null, r.WarehouseId);
                Add($"GRN:{r.Id}", upfront ? "Goods received (paid in advance)" : "Goods received", r.Number, "Receipt", r.Id, r.ReceiptDate, stock + other,
                    s => PostingBuilder.Receipt(s, stock, other, receiptCc, s.ReceiptCreditAccount(upfront)));
                if (r.Status != GoodsReceiptStatus.Reversed) continue;
                var reversal = moves.Where(m => m.ReferenceId == r.Id && m.Type == StockMovementType.ReceiptReversal).ToList();
                var removed = -reversal.Sum(m => m.Value);
                var date = reversal.Count > 0 ? reversal[0].Date : r.UpdatedAt.ToLocalTime().Date;
                Add($"GRN-REV:{r.Id}", "Goods receipt reversed", r.Number, "Receipt", r.Id, date, stock + other,
                    s => PostingBuilder.ReceiptReversal(s, stock, removed, other, receiptCc, s.ReceiptCreditAccount(upfront)));
            }

            // ---- issues
            var issues = await _uow.StockIssues.Query().AsNoTracking().Include(i => i.Lines)
                .Where(i => !i.IsDeleted && (i.Status == StockIssueStatus.Posted || i.Status == StockIssueStatus.Reversed))
                .OrderByDescending(i => i.Id).Take(MaxDocuments).ToListAsync();
            foreach (var i in issues)
            {
                var value = i.Lines.Sum(l => l.Value);
                var issueCc = CostCenter(i.ProjectId, i.WarehouseId);
                Add($"ISS:{i.Id}", "Stock issued", i.Number, "Issue", i.Id, i.IssueDate, value, s => PostingBuilder.Issue(s, value, issueCc));
                if (i.Status == StockIssueStatus.Reversed)
                    Add($"ISS-REV:{i.Id}", "Stock issue reversed", i.Number, "Issue", i.Id, i.UpdatedAt.ToLocalTime().Date, value, s => PostingBuilder.Issue(s, -value, issueCc));
            }

            // ---- direct purchases
            var purchases = await _uow.DirectPurchases.Query().AsNoTracking().Include(p => p.Lines)
                .Where(p => !p.IsDeleted && (p.Status == DirectPurchaseStatus.Posted || p.Status == DirectPurchaseStatus.Reversed))
                .OrderByDescending(p => p.Id).Take(MaxDocuments).ToListAsync();
            var purchaseIds = purchases.Select(p => p.Id).ToList();
            var purchaseMoves = await _uow.StockMovements.Query().AsNoTracking()
                .Where(m => purchaseIds.Contains(m.ReferenceId)
                            && (m.Type == StockMovementType.DirectPurchase || m.Type == StockMovementType.DirectPurchaseReversal))
                .ToListAsync();
            foreach (var p in purchases)
            {
                var received = purchaseMoves.Where(m => m.ReferenceId == p.Id && m.Type == StockMovementType.DirectPurchase).ToList();
                var stock = received.Sum(m => m.Value);
                var stocked = received.Select(m => m.ProductId).ToHashSet();
                var other = p.Lines.Where(l => !stocked.Contains(l.ProductId)).Sum(l => l.Amount);
                var reversed = p.Status == DirectPurchaseStatus.Reversed;
                var purchaseCc = CostCenter(p.ProjectId, p.WarehouseId);
                var row = new StockPostingDto
                {
                    Key = DirectPurchaseService.Key(p.Id), DocumentNumber = p.Number, Controller = "DirectPurchase", DocumentId = p.Id,
                    Date = p.PurchaseDate, Amount = stock + other
                };
                if (row.Amount != 0)
                {
                    if (p.Payment == DirectPurchasePayment.Credit && p.SupplierId is int supplierId)
                    {
                        row.Description = "Direct purchase on credit";
                        events.Add(new Event(row, _ => new List<SystemVoucherLine>(), s => PostingBuilder.DirectPurchaseCredit(s, stock, other, purchaseCc), supplierId, reversed));
                    }
                    else
                    {
                        row.Description = "Cash purchase";
                        var cash = p.CashAccountCode ?? "";
                        events.Add(new Event(row, s => PostingBuilder.DirectPurchaseCash(s, stock, other, cash, purchaseCc), OnlyIfSent: reversed));
                    }
                }
                if (!reversed) continue;
                var reversal = purchaseMoves.Where(m => m.ReferenceId == p.Id && m.Type == StockMovementType.DirectPurchaseReversal).ToList();
                var removed = -reversal.Sum(m => m.Value);
                if (removed != stock)
                    Add($"DP-DIFF:{p.Id}", "Direct purchase reversed (stock value difference)", p.Number, "DirectPurchase", p.Id,
                        reversal.Count > 0 ? reversal[0].Date : p.UpdatedAt.ToLocalTime().Date, Math.Abs(stock - removed),
                        s => PostingBuilder.DirectPurchaseReversalDifference(s, stock, removed));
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
            (await WithStatusAsync()).Where(e => !(e.OnlyIfSent && e.Row.VoucherId is null)).Select(e => e.Row)
                .Where(r => !onlyNotSent || r.VoucherId is null).ToList();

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
                if (e.Purchase is not null && e.SupplierId is int supplierId)
                {
                    // A prospect bought from on credit becomes a supplier (and an Accounting party) now.
                    var partyId = await _uow.ExecuteInTransactionAsync(() => SupplierPromotion.EnsureAsync(_uow, _supplierParties, supplierId, _user.UserName))
                                  ?? throw new PiDomainException($"{e.Row.DocumentNumber}: the supplier is not known to Accounting yet.");
                    var terms = await _uow.Suppliers.Query().AsNoTracking().Where(s => s.Id == supplierId).Select(s => s.PaymentTermsDays).FirstOrDefaultAsync();
                    var bill = await _uow.DirectPurchases.Query().AsNoTracking().Where(p => p.Id == e.Row.DocumentId).Select(p => p.BillNo).FirstOrDefaultAsync();
                    await Gateway.CreateDraftPurchaseAsync(new PurchaseVoucherRequest(Module, e.Row.Key, partyId, e.Row.Date, e.Row.Date.AddDays(terms),
                        bill ?? e.Row.DocumentNumber, $"{e.Row.Description} {e.Row.DocumentNumber}", e.Purchase(settings), null, null));
                }
                else
                    await Gateway.CreateDraftJournalAsync(new SystemVoucherRequest(Module, e.Row.Key, e.Row.Date, e.Row.DocumentNumber,
                        $"{e.Row.Description} {e.Row.DocumentNumber}", e.Lines(settings)));
            }
            catch (AccountingRejectedException ex) { throw new PiDomainException($"{e.Row.DocumentNumber}: {ex.Message}"); }
        }

        public async Task SendAsync(string key)
        {
            RequireManage();
            var settings = await RequireSettingsAsync();
            var e = (await EventsAsync()).FirstOrDefault(x => x.Row.Key == key && !x.OnlyIfSent) ?? throw new PiDomainException("That entry was not found.");
            await SendAsync(e, settings);
        }

        public async Task<int> SendAllAsync()
        {
            RequireManage();
            var settings = await RequireSettingsAsync();
            var sent = 0;
            foreach (var e in (await WithStatusAsync()).Where(x => x.Row.VoucherId is null && !x.OnlyIfSent))
            {
                try { await SendAsync(e, settings); }
                catch (PiDomainException ex) { throw new PiDomainException($"{sent} sent, then stopped. {ex.Message}"); }
                sent++;
            }
            return sent;
        }
    }
}
