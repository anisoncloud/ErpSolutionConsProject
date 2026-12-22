using Erp.Core.Contracts.Accounting;
using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Repositories;
using Erp.Modules.PurchaseInventory.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.PurchaseInventory.Services
{
    /// <summary>Goods receiving: record what was delivered, inspect it, post it into stock, and undo it.</summary>
    public interface IReceivingService
    {
        Task<List<ReceiptListItemDto>> ListAsync(GoodsReceiptStatus? status, string? term);
        Task<ReceiptDetailsDto?> GetAsync(int id);
        /// <summary>A form for a new receipt, filled with what the order still expects.</summary>
        Task<ReceiptEditDto> NewForOrderAsync(int orderId);
        Task<ReceiptEditDto?> GetForEditAsync(int id);
        /// <summary>Fills the display fields of a posted-back form.</summary>
        Task DescribeAsync(ReceiptEditDto dto);
        Task<int> SaveAsync(ReceiptEditDto dto);
        Task InspectAsync(InspectionDto dto);
        Task PostAsync(int id);
        Task CancelAsync(int id, string reason);
        Task ReverseAsync(int id, string reason);
    }

    public class ReceivingService : IReceivingService
    {
        private readonly IPurchaseInventoryUnitOfWork _uow;
        private readonly IPurchaseInventoryUserContext _user;
        private readonly SupplierLookup _suppliers;
        private readonly Erp.Core.Contracts.Construction.IProjectLookup? _projects;

        /// <param name="projects">Construction's projects: an order for a project is received into its site store. Optional.</param>
        public ReceivingService(IPurchaseInventoryUnitOfWork uow, IPurchaseInventoryUserContext user, Erp.Core.Contracts.Construction.IProjectLookup? projects = null)
        {
            _projects = projects;
            _uow = uow;
            _user = user;
            _suppliers = new SupplierLookup(uow);
        }

        private void Require(string permission)
        {
            if (!_user.HasPermission(permission)) throw new PiDomainException("You do not have permission to do this.");
        }

        private async Task<GoodsReceipt> LoadAsync(int id) =>
            await _uow.GoodsReceipts.Query().Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == id && !r.IsDeleted)
            ?? throw new PiDomainException("The goods receipt was not found.");

        private async Task<PurchaseOrder> LoadOrderAsync(int id) =>
            await _uow.PurchaseOrders.Query().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == id && !o.IsDeleted)
            ?? throw new PiDomainException("The purchase order was not found.");

        private async Task<Dictionary<int, Product>> ProductsAsync(IEnumerable<int> ids)
        {
            var list = ids.Distinct().ToList();
            return await _uow.Products.Query().AsNoTracking().Include(p => p.UnitOfMeasure).Where(p => list.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        }

        private async Task<Dictionary<int, string>> SupplierNamesAsync(IEnumerable<int> ids)
        {
            var list = ids.Distinct().ToList();
            var map = new Dictionary<int, string>();
            if (list.Count > 0)
                foreach (var s in await _suppliers.GetByIdsAsync(list)) map[s.Id] = s.Name;
            return map;
        }

        private static string SupplierLabel(Dictionary<int, string> names, int id) => names.GetValueOrDefault(id) ?? $"Supplier #{id}";

        // ================================================================ reading

        public async Task<List<ReceiptListItemDto>> ListAsync(GoodsReceiptStatus? status, string? term)
        {
            var receipts = _uow.GoodsReceipts.Query().AsNoTracking().Where(r => !r.IsDeleted);
            var orders = _uow.PurchaseOrders.Query().AsNoTracking();
            var warehouses = _uow.Warehouses.Query().AsNoTracking();
            if (status is GoodsReceiptStatus s) receipts = receipts.Where(r => r.Status == s);

            var q = from r in receipts
                    join o in orders on r.OrderId equals o.Id
                    join w in warehouses on r.WarehouseId equals w.Id
                    select new { r.Id, r.Number, r.OrderId, OrderNumber = o.Number, r.SupplierId, Warehouse = w.Name, r.ReceiptDate, r.Status, r.DeliveryNote };
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                q = q.Where(x => x.Number.Contains(t) || x.OrderNumber.Contains(t) || (x.DeliveryNote != null && x.DeliveryNote.Contains(t)));
            }
            var rows = await q.OrderByDescending(x => x.Id).Take(500).ToListAsync();
            var names = await SupplierNamesAsync(rows.Select(x => x.SupplierId));
            return rows.Select(x => new ReceiptListItemDto
            {
                Id = x.Id, Number = x.Number, OrderId = x.OrderId, OrderNumber = x.OrderNumber, SupplierName = SupplierLabel(names, x.SupplierId),
                WarehouseName = x.Warehouse, ReceiptDate = x.ReceiptDate, Status = x.Status
            }).ToList();
        }

        public async Task<ReceiptDetailsDto?> GetAsync(int id)
        {
            var r = await _uow.GoodsReceipts.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (r is null) return null;
            var order = await _uow.PurchaseOrders.Query().AsNoTracking().Include(o => o.Lines).FirstAsync(o => o.Id == r.OrderId);
            var warehouse = await _uow.Warehouses.Query().AsNoTracking().Where(w => w.Id == r.WarehouseId).Select(w => w.Name).FirstOrDefaultAsync();
            var products = await ProductsAsync(r.Lines.Select(l => l.ProductId));
            var names = await SupplierNamesAsync(new[] { r.SupplierId });
            return new ReceiptDetailsDto
            {
                Id = r.Id, Number = r.Number, OrderId = r.OrderId, OrderNumber = order.Number, SupplierName = SupplierLabel(names, r.SupplierId),
                WarehouseName = warehouse ?? "?", ReceiptDate = r.ReceiptDate, DeliveryNote = r.DeliveryNote, Notes = r.Notes, Status = r.Status,
                CreatedBy = r.CreatedBy, InspectedBy = r.InspectedBy, InspectedAt = r.InspectedAt, PostedBy = r.PostedBy, PostedAt = r.PostedAt,
                CancelReason = r.CancelReason, ReversalReason = r.ReversalReason,
                Lines = r.Lines.OrderBy(l => l.Id).Select(l => new ReceiptLineViewDto
                {
                    Id = l.Id, ProductId = l.ProductId,
                    ProductCode = products.GetValueOrDefault(l.ProductId)?.Code ?? "?", ProductName = products.GetValueOrDefault(l.ProductId)?.Name ?? "?",
                    UnitCode = products.GetValueOrDefault(l.ProductId)?.UnitOfMeasure?.Code,
                    DeliveredQuantity = l.DeliveredQuantity, AcceptedQuantity = l.AcceptedQuantity, RejectedQuantity = l.RejectedQuantity,
                    RejectionReason = l.RejectionReason, UnitCost = l.UnitCost,
                    OpenQuantity = order.Lines.FirstOrDefault(o => o.Id == l.OrderLineId)?.OpenQuantity ?? 0
                }).ToList()
            };
        }

        public async Task<ReceiptEditDto> NewForOrderAsync(int orderId)
        {
            var order = await LoadOrderAsync(orderId);
            if (!order.IsOpenForReceiving) throw new PiDomainException("This order is not open for receiving.");
            var dto = new ReceiptEditDto
            {
                OrderId = order.Id,
                // An order for a project is delivered to its site store unless another store is chosen.
                WarehouseId = order.ProjectId is int pid && _projects is not null ? (await _projects.GetAsync(pid))?.WarehouseId ?? 0 : 0,
                Lines = order.Lines.Where(l => l.OpenQuantity > 0).OrderBy(l => l.Id)
                    .Select(l => new ReceiptLineEditDto { OrderLineId = l.Id, DeliveredQuantity = l.OpenQuantity }).ToList()
            };
            await DescribeAsync(dto);
            return dto;
        }

        public async Task<ReceiptEditDto?> GetForEditAsync(int id)
        {
            var r = await _uow.GoodsReceipts.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (r is null || r.Status != GoodsReceiptStatus.Draft) return null;
            var order = await LoadOrderAsync(r.OrderId);
            var dto = new ReceiptEditDto
            {
                Id = r.Id, Number = r.Number, OrderId = r.OrderId, WarehouseId = r.WarehouseId, ReceiptDate = r.ReceiptDate,
                DeliveryNote = r.DeliveryNote, Notes = r.Notes,
                Lines = order.Lines.OrderBy(l => l.Id)
                    .Where(l => l.OpenQuantity > 0 || r.Lines.Any(x => x.OrderLineId == l.Id))
                    .Select(l => new ReceiptLineEditDto { OrderLineId = l.Id, DeliveredQuantity = r.Lines.FirstOrDefault(x => x.OrderLineId == l.Id)?.DeliveredQuantity ?? 0 })
                    .ToList()
            };
            await DescribeAsync(dto);
            return dto;
        }

        public async Task DescribeAsync(ReceiptEditDto dto)
        {
            var order = await LoadOrderAsync(dto.OrderId);
            var products = await ProductsAsync(order.Lines.Select(l => l.ProductId));
            var names = await SupplierNamesAsync(new[] { order.SupplierId });
            dto.OrderNumber = order.Number;
            dto.SupplierName = SupplierLabel(names, order.SupplierId);
            foreach (var line in dto.Lines)
            {
                var o = order.Lines.FirstOrDefault(l => l.Id == line.OrderLineId);
                if (o is null) continue;
                var p = products.GetValueOrDefault(o.ProductId);
                line.ProductLabel = p is null ? "?" : $"{p.Code} - {p.Name}";
                line.UnitCode = p?.UnitOfMeasure?.Code;
                line.OrderedQuantity = o.Quantity;
                line.OpenQuantity = o.OpenQuantity;
            }
        }

        // ================================================================ writing

        public async Task<int> SaveAsync(ReceiptEditDto dto)
        {
            Require(PurchaseInventoryPermissions.ReceiptManage);
            var today = DateTime.Today;
            var by = _user.UserName;

            return await InTransactionAsync(async () =>
            {
                GoodsReceipt? grn = dto.Id == 0 ? null : await LoadAsync(dto.Id);
                var order = await LoadOrderAsync(grn?.OrderId ?? dto.OrderId);
                if (!order.IsOpenForReceiving) throw new PiDomainException("This order is not open for receiving.");

                var warehouse = await _uow.Warehouses.GetByIdAsync(dto.WarehouseId);
                if (warehouse is null || warehouse.IsDeleted || !warehouse.IsActive) throw new PiDomainException("Choose an active warehouse.");
                // An order for a project is received into that project's site store or a general store, not another project's.
                if (order.ProjectId is int pid && _projects is not null && await _projects.FindByWarehouseAsync(warehouse.Id) is { } owner && owner.Id != pid)
                    throw new PiDomainException($"{warehouse.Name} is the store of project {owner.Code}; this order is for another project.");

                // Product and cost come from the order, never from the form.
                var inputs = dto.Lines.Where(l => l.DeliveredQuantity != 0).Select(l =>
                {
                    var o = order.Lines.FirstOrDefault(x => x.Id == l.OrderLineId) ?? throw new PiDomainException("The order line was not found.");
                    return new ReceiptLineInput(o.Id, o.ProductId, l.DeliveredQuantity, o.UnitPrice);
                }).ToList();

                if (grn is null)
                {
                    var number = await DocumentNumbers.NextAsync(_uow, "GRN", "GRN", today, by);
                    grn = GoodsReceipt.Create(number, order.Id, order.SupplierId, warehouse.Id, dto.ReceiptDate, order.OrderDate, dto.DeliveryNote, dto.Notes, today, by);
                    await _uow.GoodsReceipts.AddAsync(grn);
                }
                else grn.SetHeader(warehouse.Id, dto.ReceiptDate, order.OrderDate, dto.DeliveryNote, dto.Notes, today, by);

                grn.SetLines(inputs, by);
                await _uow.SaveChangesAsync();   // the new id exists only after the insert
                return grn.Id;
            });
        }

        public async Task InspectAsync(InspectionDto dto)
        {
            Require(PurchaseInventoryPermissions.ReceiptInspect);
            await InTransactionAsync(async () =>
            {
                var grn = await LoadAsync(dto.Id);
                var order = await LoadOrderAsync(grn.OrderId);
                grn.Inspect(dto.Lines.Select(l => new InspectionLineInput(l.LineId, l.AcceptedQuantity, l.RejectionReason)), _user.UserName, DateTime.UtcNow);
                foreach (var line in grn.Lines)
                {
                    var open = order.Lines.FirstOrDefault(o => o.Id == line.OrderLineId)?.OpenQuantity ?? 0;
                    if (line.AcceptedQuantity > open)
                        throw new PiDomainException($"Only {open:N2} is still expected on {order.Number}; reject what is over.");
                }
                return grn.Id;
            });
        }

        public async Task PostAsync(int id)
        {
            Require(PurchaseInventoryPermissions.ReceiptPost);
            var by = _user.UserName;
            await InTransactionAsync(async () =>
            {
                var grn = await LoadAsync(id);
                grn.MarkPosted(by, DateTime.UtcNow);
                var order = await LoadOrderAsync(grn.OrderId);
                var accepted = grn.Lines.Where(l => l.AcceptedQuantity > 0).OrderBy(l => l.Id).ToList();
                var products = await ProductsAsync(accepted.Select(l => l.ProductId));

                foreach (var line in accepted)
                {
                    order.RegisterReceipt(line.OrderLineId, line.AcceptedQuantity);
                    if (!products[line.ProductId].IsStocked) continue;

                    // One order line per product, so each balance is touched once per receipt.
                    var balance = await StockLedger.BalanceAsync(_uow, line.ProductId, grn.WarehouseId, by);
                    var correction = balance.ShortfallCorrection(line.AcceptedQuantity, Math.Round(line.AcceptedQuantity * line.UnitCost, 2, MidpointRounding.AwayFromZero));
                    var value = balance.Receive(line.AcceptedQuantity, line.UnitCost);
                    await StockLedger.RecordAsync(_uow, balance, StockMovementType.Receipt, grn.ReceiptDate,
                        line.AcceptedQuantity, line.UnitCost, value, grn.Id, grn.Number, by);
                    // Goods sold while the stock was below zero now get their real cost.
                    await StockLedger.CorrectShortfallAsync(_uow, balance, correction, grn.ReceiptDate, grn.Id, grn.Number, by);
                }
                return grn.Id;
            });
        }

        public async Task CancelAsync(int id, string reason)
        {
            Require(PurchaseInventoryPermissions.ReceiptManage);
            await InTransactionAsync(async () =>
            {
                var grn = await LoadAsync(id);
                grn.Cancel(reason, _user.UserName);
                return grn.Id;
            });
        }

        public async Task ReverseAsync(int id, string reason)
        {
            Require(PurchaseInventoryPermissions.ReceiptPost);
            await InTransactionAsync(async () =>
            {
                var grn = await LoadAsync(id);
                grn.MarkReversed(reason, _user.UserName);
                var lineIds = grn.Lines.Select(l => l.Id).ToList();
                if (await _uow.SupplierInvoices.Query().AnyAsync(i => !i.IsDeleted && i.Status != SupplierInvoiceStatus.Cancelled
                        && i.Lines.Any(l => lineIds.Contains(l.ReceiptLineId))))
                    throw new PiDomainException("A supplier invoice bills this receipt. Cancel the invoice first.");
                var order = await LoadOrderAsync(grn.OrderId);
                foreach (var line in grn.Lines.Where(l => l.AcceptedQuantity > 0))
                    order.ReverseReceipt(line.OrderLineId, line.AcceptedQuantity);

                // Undo exactly what posting wrote, whatever the product's "stocked" flag says today.
                var posted = await _uow.StockMovements.Query().AsNoTracking()
                    .Where(m => m.ReferenceId == grn.Id && m.Type == StockMovementType.Receipt).OrderBy(m => m.Id).ToListAsync();
                foreach (var m in posted)
                {
                    var balance = await _uow.StockBalances.Query().FirstAsync(b => b.ProductId == m.ProductId && b.WarehouseId == m.WarehouseId);
                    var value = balance.TakeBack(m.Quantity, m.UnitCost);
                    await StockLedger.RecordAsync(_uow, balance, StockMovementType.ReceiptReversal, DateTime.Today,
                        -m.Quantity, m.UnitCost, -value, grn.Id, grn.Number, _user.UserName);
                }
                return grn.Id;
            });
        }

        private Task<int> InTransactionAsync(Func<Task<int>> operation) => StockLedger.InTransactionAsync(_uow, operation);
    }
}
