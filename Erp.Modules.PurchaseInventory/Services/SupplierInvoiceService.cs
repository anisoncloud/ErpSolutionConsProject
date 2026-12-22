using Erp.Core.Contracts.Accounting;
using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Repositories;
using Erp.Modules.PurchaseInventory.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.PurchaseInventory.Services
{
    /// <summary>Supplier invoices matched to goods receipts and sent to Accounting.</summary>
    public interface ISupplierInvoiceService
    {
        Task<List<InvoiceListItemDto>> ListAsync(SupplierInvoiceStatus? status, string? term);
        Task<InvoiceDetailsDto?> GetAsync(int id);
        Task<InvoiceEditDto> NewForOrderAsync(int orderId);
        Task<InvoiceEditDto?> GetForEditAsync(int id);
        /// <summary>Fills the display fields of a posted-back form.</summary>
        Task DescribeAsync(InvoiceEditDto dto);
        Task<IReadOnlyList<PurchaseTaxCodeDto>> ListTaxCodesAsync();
        Task<int> SaveAsync(InvoiceEditDto dto);
        Task ApproveAsync(int id, string? mismatchReason);
        /// <summary>Creates the draft vouchers in Accounting. Safe to repeat.</summary>
        Task SendAsync(int id);
        Task CancelAsync(int id, string reason);
    }

    public class SupplierInvoiceService : ISupplierInvoiceService
    {
        private const string Module = AccountingPostingService.Module;
        private readonly IPurchaseInventoryUnitOfWork _uow;
        private readonly IPurchaseInventoryUserContext _user;
        private readonly SupplierLookup _suppliers;
        private readonly IPurchaseAccountingGateway? _accounting;
        private readonly ISupplierPartyService? _supplierParties;

        public SupplierInvoiceService(IPurchaseInventoryUnitOfWork uow, IPurchaseInventoryUserContext user,
            IPurchaseAccountingGateway? accounting = null, ISupplierPartyService? supplierParties = null)
        {
            _uow = uow;
            _user = user;
            _suppliers = new SupplierLookup(uow);
            _accounting = accounting;
            _supplierParties = supplierParties;
        }

        internal static string Key(int id) => $"SI:{id}";
        private static string DifferenceKey(int id) => $"SI-DIFF:{id}";

        private void Require(string permission)
        {
            if (!_user.HasPermission(permission)) throw new PiDomainException("You do not have permission to do this.");
        }

        private async Task<SupplierInvoice> LoadAsync(int id) =>
            await _uow.SupplierInvoices.Query().Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == id && !i.IsDeleted)
            ?? throw new PiDomainException("The supplier invoice was not found.");

        private async Task<decimal> ToleranceAsync() =>
            await _uow.PostingSettings.Query().AsNoTracking().Select(s => (decimal?)s.PriceTolerancePercent).FirstOrDefaultAsync() ?? 0;

        private async Task<Dictionary<int, string>> SupplierNamesAsync(IEnumerable<int> ids)
        {
            var list = ids.Distinct().ToList();
            var map = new Dictionary<int, string>();
            if (list.Count > 0)
                foreach (var s in await _suppliers.GetByIdsAsync(list)) map[s.Id] = s.Name;
            return map;
        }

        private static string SupplierLabel(Dictionary<int, string> names, int id) => names.GetValueOrDefault(id) ?? $"Supplier #{id}";

        /// <summary>Billed on invoices that are not cancelled, per receipt line, leaving out one invoice.</summary>
        private async Task<Dictionary<int, decimal>> InvoicedAsync(IReadOnlyCollection<int> receiptLineIds, int exceptInvoiceId)
        {
            var ids = receiptLineIds.ToList();
            var rows = await _uow.SupplierInvoices.Query().AsNoTracking()
                .Where(i => !i.IsDeleted && i.Status != SupplierInvoiceStatus.Cancelled && i.Id != exceptInvoiceId)
                .SelectMany(i => i.Lines).Where(l => ids.Contains(l.ReceiptLineId))
                .Select(l => new { l.ReceiptLineId, l.Quantity }).ToListAsync();
            return rows.GroupBy(r => r.ReceiptLineId).ToDictionary(g => g.Key, g => g.Sum(r => r.Quantity));
        }

        private static PiDomainException BilledUpfront(string order) =>
            new($"{order} was billed in full before delivery; its receipts need no invoice.");

        private async Task RequireNotBilledUpfrontAsync(int orderId)
        {
            var order = await _uow.PurchaseOrders.Query().AsNoTracking().Where(o => o.Id == orderId).Select(o => new { o.Number, o.UpfrontBillNo }).FirstOrDefaultAsync();
            if (order?.UpfrontBillNo != null) throw BilledUpfront(order.Number);
        }

        private async Task<List<GoodsReceipt>> PostedReceiptsAsync(int orderId) =>
            await _uow.GoodsReceipts.Query().Include(r => r.Lines)
                .Where(r => r.OrderId == orderId && !r.IsDeleted && r.Status == GoodsReceiptStatus.Posted)
                .OrderBy(r => r.Id).ToListAsync();

        // ================================================================ reading

        public async Task<List<InvoiceListItemDto>> ListAsync(SupplierInvoiceStatus? status, string? term)
        {
            var q = _uow.SupplierInvoices.Query().AsNoTracking().Include(i => i.Lines).Where(i => !i.IsDeleted);
            if (status is SupplierInvoiceStatus s) q = q.Where(i => i.Status == s);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                q = q.Where(i => i.Number.Contains(t) || i.SupplierInvoiceNo.Contains(t));
            }
            var rows = await q.OrderByDescending(i => i.Id).Take(500).ToListAsync();
            var orderIds = rows.Select(i => i.OrderId).Distinct().ToList();
            var orders = await _uow.PurchaseOrders.Query().AsNoTracking().Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Number);
            var names = await SupplierNamesAsync(rows.Select(i => i.SupplierId));
            var vouchers = _accounting is null ? null : await _accounting.FindAsync(Module, rows.Select(i => Key(i.Id)).ToList());
            return rows.Select(i => new InvoiceListItemDto
            {
                Id = i.Id, Number = i.Number, SupplierInvoiceNo = i.SupplierInvoiceNo, SupplierName = SupplierLabel(names, i.SupplierId),
                OrderId = i.OrderId, OrderNumber = orders.GetValueOrDefault(i.OrderId) ?? "?", InvoiceDate = i.InvoiceDate, Total = i.Total,
                Status = i.Status, VoucherStatus = vouchers is not null && vouchers.TryGetValue(Key(i.Id), out var v) ? v.Status : null
            }).ToList();
        }

        public async Task<InvoiceDetailsDto?> GetAsync(int id)
        {
            var inv = await _uow.SupplierInvoices.Query().AsNoTracking().Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == id && !i.IsDeleted);
            if (inv is null) return null;
            var order = await _uow.PurchaseOrders.Query().AsNoTracking().Include(o => o.Lines).FirstAsync(o => o.Id == inv.OrderId);
            var receipts = await _uow.GoodsReceipts.Query().AsNoTracking().Include(r => r.Lines).Where(r => r.OrderId == inv.OrderId).ToListAsync();
            var productIds = inv.Lines.Select(l => l.ProductId).ToList();
            var products = await _uow.Products.Query().AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
            var elsewhere = await InvoicedAsync(inv.Lines.Select(l => l.ReceiptLineId).ToList(), inv.Id);
            var tolerance = await ToleranceAsync();
            var names = await SupplierNamesAsync(new[] { inv.SupplierId });
            var codes = (await ListTaxCodesAsync()).ToDictionary(c => c.Id, c => $"{c.Code} ({c.RatePercent:0.##}%)");
            var found = _accounting is null ? null : await _accounting.FindAsync(Module, new[] { Key(id), DifferenceKey(id) });
            var voucher = found is not null && found.TryGetValue(Key(id), out var v) ? v : null;
            var difference = found is not null && found.TryGetValue(DifferenceKey(id), out var d) ? d : null;

            return new InvoiceDetailsDto
            {
                Id = inv.Id, Number = inv.Number, SupplierInvoiceNo = inv.SupplierInvoiceNo, SupplierName = SupplierLabel(names, inv.SupplierId),
                OrderId = inv.OrderId, OrderNumber = order.Number, InvoiceDate = inv.InvoiceDate, DueDate = inv.DueDate,
                VatCode = inv.VatCodeId is int vat ? codes.GetValueOrDefault(vat) ?? $"#{vat}" : null,
                WithholdingCode = inv.WithholdingCodeId is int wh ? codes.GetValueOrDefault(wh) ?? $"#{wh}" : null,
                Notes = inv.Notes, Status = inv.Status, CreatedBy = inv.CreatedBy, ApprovedBy = inv.ApprovedBy, ApprovedAt = inv.ApprovedAt,
                MismatchReason = inv.MismatchReason, CancelReason = inv.CancelReason, Total = inv.Total, ReceivedTotal = inv.ReceivedTotal,
                PriceTolerancePercent = tolerance, HasPriceMismatch = inv.HasPriceMismatch(tolerance), AccountingAvailable = _accounting is not null,
                VoucherId = voucher?.VoucherId, VoucherStatus = voucher?.Status, VoucherNo = voucher?.VoucherNo,
                NeedsDifferenceJournal = inv.Total < inv.ReceivedTotal,
                DifferenceVoucherId = difference?.VoucherId, DifferenceVoucherStatus = difference?.Status,
                Lines = inv.Lines.OrderBy(l => l.Id).Select(l =>
                {
                    var receipt = receipts.First(r => r.Lines.Any(x => x.Id == l.ReceiptLineId));
                    var received = receipt.Lines.First(x => x.Id == l.ReceiptLineId);
                    return new InvoiceMatchLineDto
                    {
                        ProductCode = products.GetValueOrDefault(l.ProductId)?.Code ?? "?", ProductName = products.GetValueOrDefault(l.ProductId)?.Name ?? "?",
                        ReceiptId = receipt.Id, ReceiptNumber = receipt.Number,
                        OrderedQuantity = order.Lines.FirstOrDefault(o => o.Id == received.OrderLineId)?.Quantity ?? 0,
                        OrderPrice = l.OrderPrice, AcceptedQuantity = received.AcceptedQuantity,
                        InvoicedElsewhere = elsewhere.GetValueOrDefault(l.ReceiptLineId),
                        Quantity = l.Quantity, UnitPrice = l.UnitPrice, Total = l.Total, PriceMatches = l.PriceMatches(tolerance)
                    };
                }).ToList()
            };
        }

        public async Task<InvoiceEditDto> NewForOrderAsync(int orderId)
        {
            var dto = new InvoiceEditDto { OrderId = orderId };
            await RequireNotBilledUpfrontAsync(orderId);
            var receipts = await PostedReceiptsAsync(orderId);
            var all = receipts.SelectMany(r => r.Lines).Where(l => l.AcceptedQuantity > 0).ToList();
            var invoiced = await InvoicedAsync(all.Select(l => l.Id).ToList(), 0);
            dto.Lines = all.Where(l => l.AcceptedQuantity > invoiced.GetValueOrDefault(l.Id))
                .Select(l => new InvoiceLineEditDto { ReceiptLineId = l.Id, Quantity = l.AcceptedQuantity - invoiced.GetValueOrDefault(l.Id), UnitPrice = l.UnitCost })
                .ToList();
            if (dto.Lines.Count == 0) throw new PiDomainException("Nothing on this order is waiting for an invoice. Post a goods receipt first.");
            await DescribeAsync(dto);
            return dto;
        }

        public async Task<InvoiceEditDto?> GetForEditAsync(int id)
        {
            var inv = await _uow.SupplierInvoices.Query().AsNoTracking().Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == id && !i.IsDeleted);
            if (inv is null || inv.Status != SupplierInvoiceStatus.Draft) return null;
            var receipts = await PostedReceiptsAsync(inv.OrderId);
            var all = receipts.SelectMany(r => r.Lines).Where(l => l.AcceptedQuantity > 0).ToList();
            var invoiced = await InvoicedAsync(all.Select(l => l.Id).ToList(), inv.Id);
            var dto = new InvoiceEditDto
            {
                Id = inv.Id, Number = inv.Number, OrderId = inv.OrderId, SupplierInvoiceNo = inv.SupplierInvoiceNo, InvoiceDate = inv.InvoiceDate,
                DueDate = inv.DueDate, VatCodeId = inv.VatCodeId, WithholdingCodeId = inv.WithholdingCodeId, Notes = inv.Notes,
                Lines = all.Where(l => inv.Lines.Any(x => x.ReceiptLineId == l.Id) || l.AcceptedQuantity > invoiced.GetValueOrDefault(l.Id))
                    .Select(l =>
                    {
                        var mine = inv.Lines.FirstOrDefault(x => x.ReceiptLineId == l.Id);
                        return new InvoiceLineEditDto { ReceiptLineId = l.Id, Quantity = mine?.Quantity ?? 0, UnitPrice = mine?.UnitPrice ?? l.UnitCost };
                    }).ToList()
            };
            await DescribeAsync(dto);
            return dto;
        }

        public async Task DescribeAsync(InvoiceEditDto dto)
        {
            var order = await _uow.PurchaseOrders.Query().AsNoTracking().FirstOrDefaultAsync(o => o.Id == dto.OrderId && !o.IsDeleted)
                        ?? throw new PiDomainException("The purchase order was not found.");
            var receipts = await PostedReceiptsAsync(dto.OrderId);
            var all = receipts.SelectMany(r => r.Lines.Select(l => (Receipt: r, Line: l))).ToList();
            var invoiced = await InvoicedAsync(all.Select(x => x.Line.Id).ToList(), dto.Id);
            var productIds = all.Select(x => x.Line.ProductId).Distinct().ToList();
            var products = await _uow.Products.Query().AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
            var names = await SupplierNamesAsync(new[] { order.SupplierId });
            dto.OrderNumber = order.Number;
            dto.SupplierName = SupplierLabel(names, order.SupplierId);
            foreach (var line in dto.Lines)
            {
                var found = all.FirstOrDefault(x => x.Line.Id == line.ReceiptLineId);
                if (found.Line is null) continue;
                var p = products.GetValueOrDefault(found.Line.ProductId);
                line.ReceiptNumber = found.Receipt.Number;
                line.ProductLabel = p is null ? "?" : $"{p.Code} - {p.Name}";
                line.AcceptedQuantity = found.Line.AcceptedQuantity;
                line.UninvoicedQuantity = found.Line.AcceptedQuantity - invoiced.GetValueOrDefault(line.ReceiptLineId);
                line.OrderPrice = found.Line.UnitCost;
            }
        }

        public async Task<IReadOnlyList<PurchaseTaxCodeDto>> ListTaxCodesAsync() =>
            _accounting is null ? Array.Empty<PurchaseTaxCodeDto>() : await _accounting.ListPurchaseTaxCodesAsync();

        // ================================================================ writing

        /// <summary>
        /// Refuses billing more than was accepted and not yet billed. Touches the receipts so that two invoices for the same
        /// goods saved at the same moment collide on the row version.
        /// </summary>
        private async Task CheckQuantitiesAsync(SupplierInvoice invoice)
        {
            var receipts = await PostedReceiptsAsync(invoice.OrderId);
            var invoiced = await InvoicedAsync(invoice.Lines.Select(l => l.ReceiptLineId).ToList(), invoice.Id);
            foreach (var line in invoice.Lines)
            {
                var receipt = receipts.FirstOrDefault(r => r.Lines.Any(x => x.Id == line.ReceiptLineId))
                              ?? throw new PiDomainException("A receipt on this invoice is no longer posted.");
                var open = receipt.Lines.First(x => x.Id == line.ReceiptLineId).AcceptedQuantity - invoiced.GetValueOrDefault(line.ReceiptLineId);
                if (line.Quantity > open) throw new PiDomainException($"Only {open:N2} is left to invoice on {receipt.Number}.");
                receipt.UpdatedAt = DateTime.UtcNow;
            }
        }

        private Task<int> InTransactionAsync(Func<Task<int>> operation) => StockLedger.InTransactionAsync(_uow, operation);

        public async Task<int> SaveAsync(InvoiceEditDto dto)
        {
            Require(PurchaseInventoryPermissions.InvoiceManage);
            var today = DateTime.Today;
            var by = _user.UserName;

            return await InTransactionAsync(async () =>
            {
                SupplierInvoice? invoice = dto.Id == 0 ? null : await LoadAsync(dto.Id);
                var orderId = invoice?.OrderId ?? dto.OrderId;
                var order = await _uow.PurchaseOrders.Query().AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted)
                            ?? throw new PiDomainException("The purchase order was not found.");
                if (order.IsBilledUpfront) throw BilledUpfront(order.Number);
                if (invoice is null)
                {
                    var number = await DocumentNumbers.NextAsync(_uow, "SI", "SI", today, by);
                    invoice = SupplierInvoice.Create(number, order.SupplierId, order.Id, by);
                    await _uow.SupplierInvoices.AddAsync(invoice);
                }
                else if (!string.Equals(invoice.CreatedBy, by, StringComparison.OrdinalIgnoreCase))
                {
                    // Otherwise someone could change a price and then approve the difference "as an outsider".
                    throw new PiDomainException("Only the person who prepared this invoice can change it.");
                }
                invoice.SetHeader(dto.SupplierInvoiceNo, dto.InvoiceDate, dto.DueDate, dto.VatCodeId, dto.WithholdingCodeId, dto.Notes, today, by);

                if (await _uow.SupplierInvoices.ExistsAsync(i => i.SupplierId == invoice.SupplierId && i.SupplierInvoiceNo == invoice.SupplierInvoiceNo
                        && i.Id != invoice.Id && i.Status != SupplierInvoiceStatus.Cancelled && !i.IsDeleted))
                    throw new PiDomainException($"Invoice {invoice.SupplierInvoiceNo} from this supplier was already entered.");

                // Product and order price come from the receipt, never from the form.
                var receiptLines = (await PostedReceiptsAsync(order.Id)).SelectMany(r => r.Lines).ToDictionary(l => l.Id);
                var inputs = dto.Lines.Where(l => l.Quantity != 0).Select(l =>
                {
                    var received = receiptLines.GetValueOrDefault(l.ReceiptLineId) ?? throw new PiDomainException("The receipt line was not found.");
                    return new InvoiceLineInput(received.Id, received.ProductId, l.Quantity, l.UnitPrice, received.UnitCost);
                }).ToList();
                invoice.SetLines(inputs, by);
                await CheckQuantitiesAsync(invoice);
                await _uow.SaveChangesAsync();   // the new id exists only after the insert
                return invoice.Id;
            });
        }

        public async Task ApproveAsync(int id, string? mismatchReason)
        {
            Require(PurchaseInventoryPermissions.InvoiceManage);
            await InTransactionAsync(async () =>
            {
                var invoice = await LoadAsync(id);
                await CheckQuantitiesAsync(invoice);
                invoice.Approve(_user.UserName, await ToleranceAsync(), _user.HasPermission(PurchaseInventoryPermissions.InvoiceApproveMismatch),
                    _user.HasPermission(PurchaseInventoryPermissions.SelfApprove), mismatchReason, DateTime.UtcNow);
                return invoice.Id;
            });
        }

        public async Task SendAsync(int id)
        {
            Require(PurchaseInventoryPermissions.PostingManage);
            var gateway = _accounting ?? throw new PiDomainException("Accounting is not available.");
            var invoice = await LoadAsync(id);
            if (invoice.Status != SupplierInvoiceStatus.Approved) throw new PiDomainException("Approve the invoice first.");
            var settings = await _uow.PostingSettings.Query().AsNoTracking().FirstOrDefaultAsync()
                           ?? throw new PiDomainException("Choose the posting accounts first.");
            settings.Validate();

            // The order's approval normally made the supplier an Accounting supplier already; this covers orders approved while
            // Accounting was not available.
            var partyId = await _uow.ExecuteInTransactionAsync(() => SupplierPromotion.EnsureAsync(_uow, _supplierParties, invoice.SupplierId, _user.UserName))
                          ?? throw new PiDomainException("This supplier is not known to Accounting yet.");

            try
            {
                var text = $"Supplier invoice {invoice.SupplierInvoiceNo} ({invoice.Number})";
                await gateway.CreateDraftPurchaseAsync(new PurchaseVoucherRequest(Module, Key(id), partyId, invoice.InvoiceDate,
                    invoice.DueDate, invoice.SupplierInvoiceNo, invoice.Notes ?? text,
                    PostingBuilder.Invoice(settings, invoice.Total, invoice.ReceivedTotal), invoice.VatCodeId, invoice.WithholdingCodeId));
                var difference = PostingBuilder.InvoiceShortfall(settings, invoice.Total, invoice.ReceivedTotal);
                if (difference.Count > 0)
                    await gateway.CreateDraftJournalAsync(new SystemVoucherRequest(Module, DifferenceKey(id), invoice.InvoiceDate,
                        invoice.SupplierInvoiceNo, $"Price difference, {text}", difference));
            }
            catch (AccountingRejectedException ex) { throw new PiDomainException(ex.Message); }
        }

        public async Task CancelAsync(int id, string reason)
        {
            Require(PurchaseInventoryPermissions.InvoiceManage);
            if (_accounting is not null)
            {
                var found = await _accounting.FindAsync(Module, new[] { Key(id), DifferenceKey(id) });
                if (found.Values.Any(v => v.Status != "Reversed"))
                    throw new PiDomainException("Accounting holds a voucher for this invoice. Delete the draft or reverse it there first.");
            }
            await InTransactionAsync(async () =>
            {
                var invoice = await LoadAsync(id);
                invoice.Cancel(reason, _user.UserName);
                return invoice.Id;
            });
        }
    }
}
