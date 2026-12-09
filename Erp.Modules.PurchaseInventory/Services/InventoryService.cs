using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Repositories;
using Erp.Modules.PurchaseInventory.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.PurchaseInventory.Services
{
    /// <summary>Warehouses and what is in them. Stock itself is changed by <see cref="IReceivingService"/>.</summary>
    public interface IInventoryService
    {
        Task<List<WarehouseDto>> ListWarehousesAsync(bool activeOnly = false);
        Task<int> SaveWarehouseAsync(WarehouseDto dto);
        Task<List<StockBalanceDto>> ListBalancesAsync(int? warehouseId, string? term);
        Task<StockCardDto?> GetStockCardAsync(int productId, int? warehouseId);
    }

    public class InventoryService : IInventoryService
    {
        private const int MaxMovements = 500;
        private readonly IPurchaseInventoryUnitOfWork _uow;
        private readonly IPurchaseInventoryUserContext _user;

        public InventoryService(IPurchaseInventoryUnitOfWork uow, IPurchaseInventoryUserContext user)
        {
            _uow = uow;
            _user = user;
        }

        public async Task<List<WarehouseDto>> ListWarehousesAsync(bool activeOnly = false)
        {
            var q = _uow.Warehouses.Query().AsNoTracking().Where(w => !w.IsDeleted);
            if (activeOnly) q = q.Where(w => w.IsActive);
            return await q.OrderBy(w => w.Code)
                .Select(w => new WarehouseDto { Id = w.Id, Code = w.Code, Name = w.Name, Address = w.Address, IsActive = w.IsActive, AllowNegativeSales = w.AllowNegativeSales }).ToListAsync();
        }

        public async Task<int> SaveWarehouseAsync(WarehouseDto dto)
        {
            if (!_user.HasPermission(PurchaseInventoryPermissions.WarehouseManage)) throw new PiDomainException("You do not have permission to do this.");
            var code = (dto.Code ?? "").Trim().ToUpperInvariant();
            var name = (dto.Name ?? "").Trim();
            if (code.Length is 0 or > 20) throw new PiDomainException("The warehouse code is required (up to 20 characters).");
            if (name.Length is 0 or > 100) throw new PiDomainException("The warehouse name is required (up to 100 characters).");
            if (dto.Address?.Length > 300) throw new PiDomainException("The address can be up to 300 characters.");
            if (await _uow.Warehouses.ExistsAsync(w => w.Code == code && w.Id != dto.Id && !w.IsDeleted))
                throw new PiDomainException($"The warehouse code '{code}' already exists.");

            Warehouse warehouse;
            if (dto.Id == 0)
            {
                warehouse = new Warehouse { CreatedBy = _user.UserName };
                await _uow.Warehouses.AddAsync(warehouse);
            }
            else
            {
                warehouse = await _uow.Warehouses.GetByIdAsync(dto.Id) ?? throw new PiDomainException("The warehouse was not found.");
                if (warehouse.IsActive && !dto.IsActive && await _uow.StockBalances.ExistsAsync(b => b.WarehouseId == dto.Id && b.Quantity != 0))
                    throw new PiDomainException("This warehouse still holds stock, so it cannot be deactivated.");
                warehouse.UpdatedBy = _user.UserName;
                warehouse.UpdatedAt = DateTime.UtcNow;
            }
            warehouse.Code = code;
            warehouse.Name = name;
            warehouse.Address = string.IsNullOrWhiteSpace(dto.Address) ? null : dto.Address.Trim();
            warehouse.IsActive = dto.IsActive;
            warehouse.AllowNegativeSales = dto.AllowNegativeSales;
            await _uow.SaveChangesAsync();
            return warehouse.Id;
        }

        public async Task<List<StockBalanceDto>> ListBalancesAsync(int? warehouseId, string? term)
        {
            var balances = _uow.StockBalances.Query().AsNoTracking().Where(b => b.Quantity != 0);
            if (warehouseId is int w) balances = balances.Where(b => b.WarehouseId == w);
            var products = _uow.Products.Query().AsNoTracking();
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                products = products.Where(p => p.Code.Contains(t) || p.Name.Contains(t));
            }
            return await ProjectAsync(balances, products);
        }

        private async Task<List<StockBalanceDto>> ProjectAsync(IQueryable<StockBalance> balances, IQueryable<Product> products)
        {
            var warehouses = _uow.Warehouses.Query().AsNoTracking();
            var rows = await (from b in balances
                              join p in products on b.ProductId equals p.Id
                              join w in warehouses on b.WarehouseId equals w.Id
                              orderby p.Code, w.Code
                              select new { Balance = b, p.Code, p.Name, Unit = p.UnitOfMeasure!.Code, Warehouse = w.Name }).ToListAsync();
            return rows.Select(r => new StockBalanceDto
            {
                ProductId = r.Balance.ProductId, ProductCode = r.Code, ProductName = r.Name, UnitCode = r.Unit,
                WarehouseId = r.Balance.WarehouseId, WarehouseName = r.Warehouse,
                Quantity = r.Balance.Quantity, AverageCost = r.Balance.AverageCost, Value = r.Balance.Value
            }).ToList();
        }

        public async Task<StockCardDto?> GetStockCardAsync(int productId, int? warehouseId)
        {
            var product = await _uow.Products.Query().AsNoTracking().Include(p => p.UnitOfMeasure).FirstOrDefaultAsync(p => p.Id == productId && !p.IsDeleted);
            if (product is null) return null;

            var balances = _uow.StockBalances.Query().AsNoTracking().Where(b => b.ProductId == productId);
            var movements = _uow.StockMovements.Query().AsNoTracking().Where(m => m.ProductId == productId);
            if (warehouseId is int id)
            {
                balances = balances.Where(b => b.WarehouseId == id);
                movements = movements.Where(m => m.WarehouseId == id);
            }
            var names = await _uow.Warehouses.Query().AsNoTracking().ToDictionaryAsync(w => w.Id, w => w.Name);
            var rows = await movements.OrderByDescending(m => m.Id).Take(MaxMovements + 1).ToListAsync();

            return new StockCardDto
            {
                ProductId = product.Id, ProductCode = product.Code, ProductName = product.Name, UnitCode = product.UnitOfMeasure?.Code,
                WarehouseId = warehouseId,
                Balances = await ProjectAsync(balances, _uow.Products.Query().AsNoTracking()),
                Truncated = rows.Count > MaxMovements,
                Movements = rows.Take(MaxMovements).Select(m => new StockMovementDto
                {
                    Date = m.Date, WarehouseName = names.GetValueOrDefault(m.WarehouseId) ?? "?", Type = m.Type,
                    ReferenceId = m.ReferenceId, ReferenceNumber = m.ReferenceNumber, Quantity = m.Quantity, UnitCost = m.UnitCost,
                    Value = m.Value, BalanceQuantity = m.BalanceQuantity, BalanceValue = m.BalanceValue
                }).ToList()
            };
        }
    }
}
