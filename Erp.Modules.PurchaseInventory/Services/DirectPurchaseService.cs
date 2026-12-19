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
    /// <summary>
    /// Goods bought and received in one step (site buying, cash purchases). Posting puts stocked goods into the store at their
    /// price; non-stock lines (carrying, labour for unloading) only cost money. Accounting entries are sent from
    /// <see cref="IAccountingPostingService"/> like the other stock events.
    /// </summary>
    public interface IDirectPurchaseService
    {
        Task<List<DirectPurchaseListItemDto>> ListAsync(DirectPurchaseStatus? status = null, string? term = null, int? projectId = null,
            DateTime? from = null, DateTime? to = null);
        Task<DirectPurchaseDetailsDto?> GetAsync(int id);
        Task<DirectPurchaseEditDto?> GetForEditAsync(int id);
        Task<DirectPurchaseFormOptions> GetFormOptionsAsync();
        Task<int> SaveAsync(DirectPurchaseEditDto dto);
        Task PostAsync(int id);
        Task CancelAsync(int id, string reason);
        /// <summary>Takes the goods out of stock again. Refused while Accounting holds a live voucher for it.</summary>
        Task ReverseAsync(int id, string reason);
    }

    public class DirectPurchaseService : IDirectPurchaseService
    {
        public static string Key(int id) => $"DP:{id}";

        private readonly IPurchaseInventoryUnitOfWork _uow;
        private readonly IPurchaseInventoryUserContext _user;
        private readonly SupplierLookup _suppliers;
        private readonly IPurchaseAccountingGateway? _accounting;
        private readonly IProjectLookup? _projects;

        public DirectPurchaseService(IPurchaseInventoryUnitOfWork uow, IPurchaseInventoryUserContext user,
            IPurchaseAccountingGateway? accounting = null, IProjectLookup? projects = null)
        {
            _uow = uow;
            _user = user;
            _suppliers = new SupplierLookup(uow);
            _accounting = accounting;
            _projects = projects;
        }

        private void Require(string permission)
        {
            if (!_user.HasPermission(permission)) throw new PiDomainException("You do not have permission to do this.");
        }

        private async Task<DirectPurchase> LoadAsync(int id) =>
            await _uow.DirectPurchases.Query().Include(p => p.Lines).FirstOrDefaultAsync(p => p.Id == id && !p.IsDeleted)
            ?? throw new PiDomainException("The purchase was not found.");

        private async Task<Dictionary<int, ProjectLookupDto>> ProjectsAsync()
        {
            if (_projects is null) return new();
            return (await _projects.ListAsync(openOnly: false)).ToDictionary(p => p.Id);
        }

        private static string? ProjectLabel(Dictionary<int, ProjectLookupDto> projects, int? id) =>
            id is int p ? projects.TryGetValue(p, out var x) ? $"{x.Code} - {x.Name}" : $"Project #{p}" : null;

        // ================================================================ reading

        public async Task<List<DirectPurchaseListItemDto>> ListAsync(DirectPurchaseStatus? status = null, string? term = null, int? projectId = null,
            DateTime? from = null, DateTime? to = null)
        {
            var q = _uow.DirectPurchases.Query().AsNoTracking().Where(p => !p.IsDeleted);
            if (status is { } s) q = q.Where(p => p.Status == s);
            if (projectId is int pid) q = q.Where(p => p.ProjectId == pid);
            if (from is DateTime f) q = q.Where(p => p.PurchaseDate >= f.Date);
            if (to is DateTime t) q = q.Where(p => p.PurchaseDate <= t.Date);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var x = term.Trim();
                var supplierIds = (await _suppliers.SearchAsync(x, activeOnly: false, 500)).Select(r => r.Id).ToList();
                q = q.Where(p => p.Number.Contains(x) || (p.BillNo != null && p.BillNo.Contains(x)) || (p.VendorName != null && p.VendorName.Contains(x))
                                 || (p.SupplierId != null && supplierIds.Contains(p.SupplierId.Value)));
            }
            var rows = await q.OrderByDescending(p => p.PurchaseDate).ThenByDescending(p => p.Id).Take(500)
                .Select(p => new
                {
                    p.Id, p.Number, p.PurchaseDate, p.WarehouseId, p.ProjectId, p.SupplierId, p.VendorName, p.BillNo, p.Payment, p.Status,
                    Total = p.Lines.Sum(l => l.Amount)
                }).ToListAsync();

            var warehouses = await _uow.Warehouses.Query().AsNoTracking().ToDictionaryAsync(w => w.Id, w => w.Name);
            var suppliers = (await _suppliers.GetByIdsAsync(rows.Where(r => r.SupplierId != null).Select(r => r.SupplierId!.Value))).ToDictionary(s => s.Id, s => s.Name);
            var projects = await ProjectsAsync();
            return rows.Select(r => new DirectPurchaseListItemDto
            {
                Id = r.Id, Number = r.Number, PurchaseDate = r.PurchaseDate, WarehouseName = warehouses.GetValueOrDefault(r.WarehouseId) ?? "?",
                ProjectLabel = ProjectLabel(projects, r.ProjectId), HasSupplier = r.SupplierId != null,
                SellerName = r.SupplierId is int sid ? suppliers.GetValueOrDefault(sid) ?? "?" : r.VendorName ?? "",
                BillNo = r.BillNo, Payment = r.Payment, Total = r.Total, Status = r.Status
            }).ToList();
        }

        public async Task<DirectPurchaseDetailsDto?> GetAsync(int id)
        {
            var p = await _uow.DirectPurchases.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (p is null) return null;
            var productIds = p.Lines.Select(l => l.ProductId).Distinct().ToList();
            var products = await _uow.Products.Query().AsNoTracking().Include(x => x.UnitOfMeasure).Where(x => productIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id);
            var warehouse = await _uow.Warehouses.Query().AsNoTracking().Where(w => w.Id == p.WarehouseId).Select(w => w.Name).FirstOrDefaultAsync();
            var supplier = p.SupplierId is int sid ? await _suppliers.GetByIdAsync(sid) : null;
            var projects = await ProjectsAsync();

            var dto = new DirectPurchaseDetailsDto
            {
                Id = p.Id, Number = p.Number, PurchaseDate = p.PurchaseDate, WarehouseId = p.WarehouseId, WarehouseName = warehouse ?? "?",
                ProjectId = p.ProjectId, ProjectLabel = ProjectLabel(projects, p.ProjectId), SupplierId = p.SupplierId,
                SellerName = supplier?.Name ?? p.VendorName ?? "", BillNo = p.BillNo, Payment = p.Payment, CashAccountCode = p.CashAccountCode,
                Notes = p.Notes, Status = p.Status, CreatedBy = p.CreatedBy, CreatedAt = p.CreatedAt, PostedBy = p.PostedBy, PostedAt = p.PostedAt,
                CancelReason = p.CancelReason, ReversalReason = p.ReversalReason,
                Lines = p.Lines.OrderBy(l => l.LineNo).Select(l =>
                {
                    var product = products.GetValueOrDefault(l.ProductId);
                    return new DirectPurchaseLineDto
                    {
                        ProductId = l.ProductId, ProductCode = product?.Code ?? "?", ProductName = product?.Name ?? "?", UnitCode = product?.UnitOfMeasure?.Code,
                        IsStocked = product?.IsStocked ?? false, Quantity = l.Quantity, UnitPrice = l.UnitPrice, Amount = l.Amount,
                        TruckCount = l.TruckCount, VehicleNo = l.VehicleNo, ChallanNo = l.ChallanNo
                    };
                }).ToList()
            };
            if (_accounting is not null)
            {
                if (p.CashAccountCode is not null)
                    dto.CashAccountName = (await _accounting.ListCashAccountsAsync()).FirstOrDefault(a => a.Code == p.CashAccountCode)?.Name;
                if (p.Status is DirectPurchaseStatus.Posted or DirectPurchaseStatus.Reversed
                    && (await _accounting.FindAsync(AccountingPostingService.Module, new[] { Key(p.Id) })).TryGetValue(Key(p.Id), out var v))
                {
                    dto.VoucherId = v.VoucherId;
                    dto.VoucherNo = v.VoucherNo;
                    dto.VoucherStatus = v.Status;
                }
            }
            return dto;
        }

        public async Task<DirectPurchaseEditDto?> GetForEditAsync(int id)
        {
            var p = await _uow.DirectPurchases.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (p is null || p.Status != DirectPurchaseStatus.Draft) return null;
            return new DirectPurchaseEditDto
            {
                Id = p.Id, Number = p.Number, PurchaseDate = p.PurchaseDate, WarehouseId = p.WarehouseId, ProjectId = p.ProjectId,
                SupplierId = p.SupplierId, VendorName = p.VendorName, BillNo = p.BillNo, Payment = p.Payment, CashAccountCode = p.CashAccountCode,
                Notes = p.Notes,
                Lines = p.Lines.OrderBy(l => l.LineNo).Select(l => new DirectPurchaseLineEditDto
                {
                    ProductId = l.ProductId, Quantity = l.Quantity, UnitPrice = l.UnitPrice, TruckCount = l.TruckCount, VehicleNo = l.VehicleNo, ChallanNo = l.ChallanNo
                }).ToList()
            };
        }

        public async Task<DirectPurchaseFormOptions> GetFormOptionsAsync() => new()
        {
            Warehouses = await _uow.Warehouses.Query().AsNoTracking().Where(w => !w.IsDeleted && w.IsActive).OrderBy(w => w.Code)
                .Select(w => new WarehouseDto { Id = w.Id, Code = w.Code, Name = w.Name, Address = w.Address, IsActive = w.IsActive, AllowNegativeSales = w.AllowNegativeSales })
                .ToListAsync(),
            Products = await _uow.Products.Query().AsNoTracking().Where(p => !p.IsDeleted && p.IsActive).OrderBy(p => p.Code)
                .Select(p => new ProductDto
                {
                    Id = p.Id, Code = p.Code, Name = p.Name, CategoryId = p.CategoryId, UnitOfMeasureId = p.UnitOfMeasureId,
                    UnitCode = p.UnitOfMeasure!.Code, IsStocked = p.IsStocked, PurchasePrice = p.PurchasePrice, IsActive = p.IsActive
                }).ToListAsync(),
            Suppliers = await _suppliers.OptionsAsync(),
            Projects = _projects is null ? Array.Empty<ProjectLookupDto>() : await _projects.ListAsync(openOnly: true),
            CashAccounts = _accounting is null ? Array.Empty<PostingAccountDto>() : await _accounting.ListCashAccountsAsync()
        };

        // ================================================================ writing

        public async Task<int> SaveAsync(DirectPurchaseEditDto dto)
        {
            Require(PurchaseInventoryPermissions.DirectPurchaseManage);
            var today = DateTime.Today;
            var by = _user.UserName;
            var lines = (dto.Lines ?? new()).Where(l => l.ProductId != 0)
                .Select(l => new DirectPurchaseLineInput(l.ProductId, l.Quantity, l.UnitPrice, l.TruckCount, l.VehicleNo, l.ChallanNo)).ToList();

            var (warehouseId, projectId) = await ResolveStoreAsync(dto.WarehouseId, dto.ProjectId, dto.Id);
            if (dto.SupplierId is int sid)
            {
                var supplier = await _suppliers.GetByIdAsync(sid);
                if (supplier is null || !supplier.IsActive) throw new PiDomainException("Choose an active supplier, or leave it empty for a cash purchase.");
            }
            if (dto.Payment == DirectPurchasePayment.Cash && _accounting is not null && !string.IsNullOrWhiteSpace(dto.CashAccountCode)
                && !(await _accounting.ListCashAccountsAsync()).Any(a => string.Equals(a.Code, dto.CashAccountCode.Trim(), StringComparison.OrdinalIgnoreCase)))
                throw new PiDomainException($"'{dto.CashAccountCode}' is not an active cash or bank account in Accounting.");
            await RequireProductsAsync(lines.Select(l => l.ProductId));

            return await StockLedger.InTransactionAsync(_uow, async () =>
            {
                DirectPurchase purchase;
                if (dto.Id == 0)
                {
                    var number = await DocumentNumbers.NextAsync(_uow, "DP", "DP", today, by);
                    purchase = DirectPurchase.Create(number, dto.PurchaseDate, warehouseId, projectId, dto.SupplierId, dto.VendorName, dto.BillNo,
                        dto.Payment, dto.CashAccountCode, dto.Notes, today, by);
                    await _uow.DirectPurchases.AddAsync(purchase);
                }
                else
                {
                    purchase = await LoadAsync(dto.Id);
                    purchase.SetHeader(dto.PurchaseDate, warehouseId, projectId, dto.SupplierId, dto.VendorName, dto.BillNo, dto.Payment,
                        dto.CashAccountCode, dto.Notes, today, by);
                }
                purchase.SetLines(lines, by);
                await _uow.SaveChangesAsync();
                return purchase.Id;
            });
        }

        /// <summary>
        /// The store and project go together: a project's purchases go into its site store unless another store is chosen, and
        /// goods put into a site store belong to that store's project.
        /// </summary>
        private async Task<(int WarehouseId, int? ProjectId)> ResolveStoreAsync(int warehouseId, int? projectId, int purchaseId)
        {
            if (projectId is <= 0) projectId = null;
            ProjectLookupDto? project = null;
            if (projectId is int pid)
            {
                if (_projects is null) throw new PiDomainException("Projects are not available.");
                project = await _projects.GetAsync(pid) ?? throw new PiDomainException("The project was not found.");
                var keeping = purchaseId != 0 && await _uow.DirectPurchases.ExistsAsync(p => p.Id == purchaseId && p.ProjectId == pid);
                if (!keeping && (!project.IsActive || project.Status == "Completed"))
                    throw new PiDomainException($"Project {project.Code} is closed for new purchases.");
                if (warehouseId <= 0) warehouseId = project.WarehouseId ?? 0;
            }
            if (warehouseId <= 0) throw new PiDomainException("Choose the store the goods go into.");
            var warehouse = await _uow.Warehouses.GetByIdAsync(warehouseId);
            if (warehouse is null || warehouse.IsDeleted || !warehouse.IsActive) throw new PiDomainException("Choose an active store.");

            if (_projects is not null && await _projects.FindByWarehouseAsync(warehouseId) is { } owner)
            {
                if (projectId is null) projectId = owner.Id;
                else if (owner.Id != projectId)
                    throw new PiDomainException($"{warehouse.Name} is the store of project {owner.Code}, not of {project?.Code}.");
            }
            return (warehouseId, projectId);
        }

        private async Task RequireProductsAsync(IEnumerable<int> ids)
        {
            var list = ids.Distinct().ToList();
            var found = await _uow.Products.Query().AsNoTracking().Where(p => list.Contains(p.Id) && !p.IsDeleted && p.IsActive).CountAsync();
            if (found != list.Count) throw new PiDomainException("A product on the purchase is not active or does not exist.");
        }

        public async Task PostAsync(int id)
        {
            Require(PurchaseInventoryPermissions.DirectPurchasePost);
            var by = _user.UserName;
            await StockLedger.InTransactionAsync(_uow, async () =>
            {
                var purchase = await LoadAsync(id);
                purchase.MarkPosted(by, DateTime.UtcNow);
                var warehouse = await _uow.Warehouses.GetByIdAsync(purchase.WarehouseId);
                if (warehouse is null || warehouse.IsDeleted || !warehouse.IsActive) throw new PiDomainException("The store is no longer active.");
                var ids = purchase.Lines.Select(l => l.ProductId).Distinct().ToList();
                var products = await _uow.Products.Query().AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
                if (products.Count != ids.Count) throw new PiDomainException("A product on the purchase no longer exists.");

                // Each line is its own movement, so every truck's rate shows on the stock card; a product's balance is
                // loaded once and reused for its other lines (a new balance is not visible to a second query until saved).
                var balances = new Dictionary<int, StockBalance>();
                foreach (var line in purchase.Lines.OrderBy(l => l.LineNo))
                {
                    if (!products[line.ProductId].IsStocked) continue;
                    if (!balances.TryGetValue(line.ProductId, out var balance))
                        balances[line.ProductId] = balance = await StockLedger.BalanceAsync(_uow, line.ProductId, purchase.WarehouseId, by);
                    var correction = balance.ShortfallCorrection(line.Quantity, line.Amount);
                    var value = balance.Receive(line.Quantity, line.UnitPrice);
                    await StockLedger.RecordAsync(_uow, balance, StockMovementType.DirectPurchase, purchase.PurchaseDate,
                        line.Quantity, line.UnitPrice, value, purchase.Id, purchase.Number, by);
                    await StockLedger.CorrectShortfallAsync(_uow, balance, correction, purchase.PurchaseDate, purchase.Id, purchase.Number, by);
                }
                return purchase.Id;
            });
        }

        public async Task CancelAsync(int id, string reason)
        {
            Require(PurchaseInventoryPermissions.DirectPurchaseManage);
            await StockLedger.InTransactionAsync(_uow, async () =>
            {
                var purchase = await LoadAsync(id);
                purchase.Cancel(reason, _user.UserName);
                return purchase.Id;
            });
        }

        public async Task ReverseAsync(int id, string reason)
        {
            Require(PurchaseInventoryPermissions.DirectPurchasePost);
            var by = _user.UserName;
            if (_accounting is not null
                && (await _accounting.FindAsync(AccountingPostingService.Module, new[] { Key(id) })).TryGetValue(Key(id), out var voucher)
                && voucher.Status != "Reversed")
                throw new PiDomainException(voucher.Status == "Posted"
                    ? $"Accounting has posted this purchase (voucher {voucher.VoucherNo}). Reverse that voucher in Accounting first."
                    : $"Accounting has a voucher for this purchase that is not posted (status {voucher.Status}). Delete it in Accounting first.");

            await StockLedger.InTransactionAsync(_uow, async () =>
            {
                var purchase = await LoadAsync(id);
                purchase.MarkReversed(reason, by);
                var today = DateTime.Today;
                // Undo exactly what posting wrote, whatever the product's "stocked" flag says today.
                var posted = await _uow.StockMovements.Query().AsNoTracking()
                    .Where(m => m.ReferenceId == purchase.Id && m.Type == StockMovementType.DirectPurchase).OrderBy(m => m.Id).ToListAsync();
                var balances = new Dictionary<int, StockBalance>();
                foreach (var m in posted)
                {
                    if (!balances.TryGetValue(m.ProductId, out var balance))
                        balances[m.ProductId] = balance = await _uow.StockBalances.Query().FirstAsync(b => b.ProductId == m.ProductId && b.WarehouseId == m.WarehouseId);
                    decimal value;
                    try { value = balance.TakeBack(m.Quantity, m.UnitCost); }
                    catch (PiDomainException)
                    {
                        var code = await _uow.Products.Query().Where(p => p.Id == m.ProductId).Select(p => p.Code).FirstAsync();
                        throw new PiDomainException($"Only {balance.Quantity:N2} of {code} is left in the store, so this purchase cannot be reversed. Some of it has been issued.");
                    }
                    await StockLedger.RecordAsync(_uow, balance, StockMovementType.DirectPurchaseReversal, today,
                        -m.Quantity, m.UnitCost, -value, purchase.Id, purchase.Number, by);
                }
                return purchase.Id;
            });
        }
    }
}
