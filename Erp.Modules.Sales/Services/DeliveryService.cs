using Erp.Core.Contracts.Inventory;
using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Repositories;
using Erp.Modules.Sales.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Sales.Services
{
    /// <summary>
    /// Deliveries (DN-) against approved orders. Posting issues stock through <see cref="IStockService"/> in the same transaction
    /// (below zero where the warehouse allows), on the server's date, and records each line's cost.
    /// </summary>
    public interface IDeliveryService
    {
        bool Available { get; }
        Task<List<DeliveryListItemDto>> ListAsync(string? term, DeliveryStatus? status);
        Task<DeliveryDto?> GetAsync(int id);
        Task<List<DeliveryRefDto>> ListForOrderAsync(int orderId);
        Task<DeliveryEditDto> NewForOrderAsync(int orderId);
        Task<DeliveryEditDto?> GetForEditAsync(int id);
        Task<int> SaveAsync(DeliveryEditDto dto);
        Task PostAsync(int id);
        Task CancelAsync(int id, string reason);
        Task ReverseAsync(int id, string reason);
        Task<IReadOnlyList<StockWarehouseDto>> ListWarehousesAsync();
        /// <summary>Fills a form's display fields again (after a refused save).</summary>
        Task FillAsync(DeliveryEditDto dto);
        /// <summary>Ends an approved or partly delivered order: the rest will not be delivered.</summary>
        Task CloseOrderAsync(int orderId, string reason);
    }

    public class DeliveryService : IDeliveryService
    {
        private readonly ISalesUnitOfWork _uow;
        private readonly ISalesUserContext _user;
        private readonly IStockService? _stock;

        public DeliveryService(ISalesUnitOfWork uow, ISalesUserContext user, IStockService? stock = null)
        {
            _uow = uow;
            _user = user;
            _stock = stock;
        }

        public bool Available => _stock is not null;

        private IStockService Stock => _stock ?? throw new SalesDomainException("Stock (Purchase & Inventory) is not available.");

        private void Require(string permission)
        {
            if (!_user.HasPermission(permission)) throw new SalesDomainException("You do not have permission to do this.");
        }

        private async Task<Delivery> LoadAsync(int id) =>
            await _uow.Deliveries.Query().Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == id && !d.IsDeleted)
            ?? throw new SalesDomainException("The delivery was not found.");

        private async Task<SalesOrder> LoadOrderAsync(int id) =>
            await _uow.SalesOrders.Query().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == id && !o.IsDeleted)
            ?? throw new SalesDomainException("The order was not found.");

        public async Task<IReadOnlyList<StockWarehouseDto>> ListWarehousesAsync() =>
            _stock is null ? Array.Empty<StockWarehouseDto>() : await _stock.ListWarehousesAsync();

        private async Task<Dictionary<int, string>> WarehouseNamesAsync() =>
            (await ListWarehousesAsync()).ToDictionary(w => w.Id, w => $"{w.Code} - {w.Name}");

        private static string StatusText(DeliveryStatus s) => s.ToString();

        public async Task<List<DeliveryListItemDto>> ListAsync(string? term, DeliveryStatus? status)
        {
            var q = _uow.Deliveries.Query().AsNoTracking().Where(d => !d.IsDeleted);
            if (status is DeliveryStatus st) q = q.Where(d => d.Status == st);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                var customers = _uow.Customers.Query().Where(c => c.Name.Contains(t) || c.Code.Contains(t)).Select(c => c.Id);
                var orders = _uow.SalesOrders.Query().Where(o => o.Number.Contains(t)).Select(o => o.Id);
                q = q.Where(d => d.Number.Contains(t) || customers.Contains(d.CustomerId) || orders.Contains(d.SalesOrderId));
            }
            var rows = await q.OrderByDescending(d => d.Id).Take(500).ToListAsync();
            var orderIds = rows.Select(r => r.SalesOrderId).Distinct().ToList();
            var orderNumbers = await _uow.SalesOrders.Query().AsNoTracking().Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Number);
            var names = await DocumentViews.CustomerNamesAsync(_uow, rows.Select(r => r.CustomerId));
            var warehouses = await WarehouseNamesAsync();
            return rows.Select(d => new DeliveryListItemDto
            {
                Id = d.Id, Number = d.Number, DeliveryDate = d.DeliveryDate, SalesOrderId = d.SalesOrderId,
                OrderNumber = orderNumbers.GetValueOrDefault(d.SalesOrderId, ""), CustomerName = names.GetValueOrDefault(d.CustomerId)?.Name ?? "",
                WarehouseName = warehouses.GetValueOrDefault(d.WarehouseId, "?"), Status = StatusText(d.Status)
            }).ToList();
        }

        public async Task<List<DeliveryRefDto>> ListForOrderAsync(int orderId) =>
            (await _uow.Deliveries.Query().AsNoTracking().Where(d => d.SalesOrderId == orderId && !d.IsDeleted).OrderBy(d => d.Id).ToListAsync())
                .Select(d => new DeliveryRefDto(d.Id, d.Number, d.DeliveryDate, StatusText(d.Status))).ToList();

        public async Task<DeliveryDto?> GetAsync(int id)
        {
            var d = await _uow.Deliveries.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (d is null) return null;
            var order = await _uow.SalesOrders.Query().AsNoTracking().Include(o => o.Lines).FirstAsync(o => o.Id == d.SalesOrderId);
            var customer = (await DocumentViews.CustomerNamesAsync(_uow, new[] { d.CustomerId })).GetValueOrDefault(d.CustomerId);
            return new DeliveryDto
            {
                Id = d.Id, Number = d.Number, Status = StatusText(d.Status), SalesOrderId = d.SalesOrderId, OrderNumber = order.Number,
                CustomerId = d.CustomerId, CustomerName = customer?.Name ?? "", DeliveryAddress = order.DeliveryAddress, WarehouseId = d.WarehouseId,
                WarehouseName = (await WarehouseNamesAsync()).GetValueOrDefault(d.WarehouseId, "?"), DeliveryDate = d.DeliveryDate, StockDate = d.StockDate,
                Notes = d.Notes, CreatedBy = d.CreatedBy, PostedBy = d.PostedBy, CancelReason = d.CancelReason, ReverseReason = d.ReverseReason,
                ReversedBy = d.ReversedBy, ReverseStockDate = d.ReverseStockDate, TotalCost = d.TotalCost,
                CanReverse = d.Status == DeliveryStatus.Posted && d.Lines.All(l =>
                    order.Lines.First(ol => ol.Id == l.SalesOrderLineId) is var ol && ol.DeliveredQuantity - l.Quantity >= ol.InvoicedQuantity),
                Lines = d.Lines.OrderBy(l => l.Id).Select(l => new DeliveryLineDto
                {
                    Id = l.Id, ProductCode = l.ProductCode, ProductName = l.ProductName, UnitCode = l.UnitCode, Kind = l.Kind,
                    Quantity = l.Quantity, Stocked = l.Stocked, Cost = l.Cost
                }).ToList()
            };
        }

        /// <summary>A form with every goods line still to deliver, at its remaining quantity.</summary>
        public async Task<DeliveryEditDto> NewForOrderAsync(int orderId)
        {
            var order = await _uow.SalesOrders.Query().AsNoTracking().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted)
                        ?? throw new SalesDomainException("The order was not found.");
            if (order.Status is not (SalesOrderStatus.Approved or SalesOrderStatus.PartiallyDelivered))
                throw new SalesDomainException("Only an approved order that is not fully delivered can be delivered.");
            var warehouses = await ListWarehousesAsync();
            var dto = new DeliveryEditDto { SalesOrderId = order.Id, WarehouseId = warehouses.Count == 1 ? warehouses[0].Id : 0 };
            dto.Lines = order.Lines.Where(l => l.Kind != CatalogItemKind.Service && l.DeliveredQuantity < l.Quantity).OrderBy(l => l.Id)
                .Select(l => new DeliveryLineEditDto { SalesOrderLineId = l.Id, Quantity = l.Quantity - l.DeliveredQuantity }).ToList();
            if (dto.Lines.Count == 0) throw new SalesDomainException("Nothing on this order is left to deliver.");
            await FillAsync(dto);
            return dto;
        }

        public async Task<DeliveryEditDto?> GetForEditAsync(int id)
        {
            var d = await _uow.Deliveries.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (d is null) return null;
            var dto = new DeliveryEditDto { Id = d.Id, SalesOrderId = d.SalesOrderId, WarehouseId = d.WarehouseId, DeliveryDate = d.DeliveryDate, Notes = d.Notes };
            var order = await _uow.SalesOrders.Query().AsNoTracking().Include(o => o.Lines).FirstAsync(o => o.Id == d.SalesOrderId);
            // Every line still open on the order, with this delivery's quantity where it has one.
            dto.Lines = order.Lines.Where(l => l.Kind != CatalogItemKind.Service && l.DeliveredQuantity < l.Quantity).OrderBy(l => l.Id)
                .Select(l => new DeliveryLineEditDto { SalesOrderLineId = l.Id, Quantity = d.Lines.FirstOrDefault(x => x.SalesOrderLineId == l.Id)?.Quantity ?? 0 }).ToList();
            await FillAsync(dto);
            return dto;
        }

        /// <summary>The display fields of a form: item, ordered, still to deliver, and stock in the chosen warehouse.</summary>
        public async Task FillAsync(DeliveryEditDto dto)
        {
            var order = await _uow.SalesOrders.Query().AsNoTracking().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == dto.SalesOrderId);
            if (order is null) return;
            dto.OrderNumber = order.Number;
            dto.CustomerName = (await DocumentViews.CustomerNamesAsync(_uow, new[] { order.CustomerId })).GetValueOrDefault(order.CustomerId)?.Name;
            var stock = dto.WarehouseId > 0 && _stock is not null
                ? (await _stock.GetAvailableAsync(dto.WarehouseId, order.Lines.Select(l => l.ProductId))).ToDictionary(s => s.ProductId, s => s.Quantity)
                : new Dictionary<int, decimal>();
            foreach (var l in dto.Lines)
            {
                var ol = order.Lines.FirstOrDefault(x => x.Id == l.SalesOrderLineId);
                if (ol is null) continue;
                l.ProductCode = ol.ProductCode; l.ProductName = ol.ProductName; l.UnitCode = ol.UnitCode;
                l.Stocked = ol.Kind == CatalogItemKind.Stock; l.Ordered = ol.Quantity; l.ToDeliver = ol.Quantity - ol.DeliveredQuantity;
                l.InStock = l.Stocked && stock.TryGetValue(ol.ProductId, out var q) ? q : null;
            }
        }

        public async Task<int> SaveAsync(DeliveryEditDto dto)
        {
            Require(SalesPermissions.DeliveryPost);
            var by = _user.UserName;
            var today = DateTime.Today;
            var warehouse = (await Stock.ListWarehousesAsync()).FirstOrDefault(w => w.Id == dto.WarehouseId)
                            ?? throw new SalesDomainException("Choose an active warehouse.");
            try
            {
                return await _uow.ExecuteInTransactionAsync(async () =>
                {
                    Delivery d;
                    SalesOrder order;
                    if (dto.Id == 0)
                    {
                        order = await LoadOrderAsync(dto.SalesOrderId);
                        if (order.Status is not (SalesOrderStatus.Approved or SalesOrderStatus.PartiallyDelivered))
                            throw new SalesDomainException("Only an approved order that is not fully delivered can be delivered.");
                        d = Delivery.Create(await DocumentNumbers.NextAsync(_uow, "DN", "DN", today, by), order, warehouse.Id, dto.DeliveryDate, dto.Notes, today, by);
                        await _uow.Deliveries.AddAsync(d);
                    }
                    else
                    {
                        d = await LoadAsync(dto.Id);
                        order = await LoadOrderAsync(d.SalesOrderId);
                        d.SetHeader(order, warehouse.Id, dto.DeliveryDate, dto.Notes, today, by);
                    }
                    d.SetLines(order, dto.Lines.Select(l => new DeliveryLineInput(l.SalesOrderLineId, l.Quantity)), by);
                    await _uow.SaveChangesAsync();
                    return d.Id;
                });
            }
            catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException?.Message.Contains("IX_", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new SalesDomainException("Someone else saved at the same moment. Please try again.");
            }
        }

        public async Task PostAsync(int id)
        {
            Require(SalesPermissions.DeliveryPost);
            var by = _user.UserName;
            var stock = Stock;
            await InTransactionAsync(async () =>
            {
                var d = await LoadAsync(id);
                var order = await LoadOrderAsync(d.SalesOrderId);
                d.Post(DateTime.Today, DateTime.UtcNow, by);
                foreach (var line in d.Lines) order.RegisterDelivery(line.SalesOrderLineId, line.Quantity);

                var lines = d.Lines.OrderBy(l => l.Id).ToList();
                var results = await stock.IssueForSaleAsync(
                    lines.Select(l => new SaleIssueRequest(Key(d, l), l.ProductId, d.WarehouseId, l.Quantity, d.Id, d.Number)).ToList(), by);
                foreach (var l in lines)
                {
                    var r = results.Single(x => x.SourceKey == Key(d, l));
                    d.SetCost(l.Id, r.Cost, r.Stocked);
                }
            });
        }

        private static string Key(Delivery d, DeliveryLine l) => $"DN:{d.Id}:{l.Id}";
        private static string ReverseKey(Delivery d, DeliveryLine l) => $"DN-REV:{d.Id}:{l.Id}";

        public async Task CancelAsync(int id, string reason)
        {
            Require(SalesPermissions.DeliveryPost);
            var d = await LoadAsync(id);
            d.Cancel(reason, _user.UserName);
            await _uow.SaveChangesAsync();
        }

        public async Task ReverseAsync(int id, string reason)
        {
            Require(SalesPermissions.DeliveryPost);
            var by = _user.UserName;
            var stock = Stock;
            await InTransactionAsync(async () =>
            {
                var d = await LoadAsync(id);
                var order = await LoadOrderAsync(d.SalesOrderId);
                d.Reverse(reason, DateTime.Today, by);
                foreach (var line in d.Lines) order.ReverseDelivery(line.SalesOrderLineId, line.Quantity);
                // Back in with exactly the cost each line left with.
                var back = d.Lines.Where(l => l.Stocked).OrderBy(l => l.Id)
                    .Select(l => new SaleReturnRequest(ReverseKey(d, l), l.ProductId, d.WarehouseId, l.Quantity, l.Cost, d.Id, d.Number)).ToList();
                if (back.Count > 0) await stock.ReturnFromSaleAsync(back, by);
            });
        }

        public async Task CloseOrderAsync(int orderId, string reason)
        {
            Require(SalesPermissions.OrderManage);
            var order = await LoadOrderAsync(orderId);
            if (await _uow.Deliveries.Query().AnyAsync(d => d.SalesOrderId == orderId && !d.IsDeleted && d.Status == DeliveryStatus.Draft))
                throw new SalesDomainException("A draft delivery is still open on this order. Post or cancel it first.");
            order.Close(reason, _user.UserName);
            await _uow.SaveChangesAsync();
        }

        private async Task InTransactionAsync(Func<Task> work)
        {
            try
            {
                await _uow.ExecuteInTransactionAsync(work);
            }
            catch (StockRejectedException ex) { throw new SalesDomainException(ex.Message); }
            catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException?.Message.Contains("IX_", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new SalesDomainException("Someone else changed this delivery, its order or the stock at the same moment. Please try again.");
            }
        }
    }
}
