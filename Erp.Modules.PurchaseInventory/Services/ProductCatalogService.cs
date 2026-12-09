using Erp.Core.Contracts.Accounting;
using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Repositories;
using Erp.Modules.PurchaseInventory.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.PurchaseInventory.Services
{
    public interface IProductCatalogService
    {
        // Units
        Task<List<UnitOfMeasureDto>> ListUnitsAsync(bool activeOnly = false);
        Task<int> SaveUnitAsync(UnitOfMeasureDto dto);
        // Categories
        Task<List<CategoryDto>> ListCategoriesAsync(bool activeOnly = false);
        Task<CategoryDto?> GetCategoryAsync(int id);
        Task<int> SaveCategoryAsync(CategoryDto dto);
        Task SetCategoryActiveAsync(int id, bool active);
        // Products
        Task<List<ProductDto>> ListProductsAsync(string? term, int? categoryId, bool activeOnly = false);
        Task<ProductDto?> GetProductAsync(int id);
        Task<int> SaveProductAsync(ProductDto dto);
        Task SetProductActiveAsync(int id, bool active);
        Task<List<ProductPriceDto>> GetPriceHistoryAsync(int productId);
        /// <summary>Output VAT codes to choose for selling a product; empty when Accounting is not available.</summary>
        Task<IReadOnlyList<SalesTaxCodeDto>> ListSalesVatCodesAsync();
        // Product <-> supplier
        bool SuppliersAvailable { get; }
        Task<List<SupplierProductDto>> ListProductSuppliersAsync(int productId);
        Task<List<SupplierProductDto>> ListSupplierProductsAsync(int supplierId);
        Task<List<SupplierOptionDto>> SearchSuppliersAsync(string? term);
        Task<int> SaveProductSupplierAsync(SupplierProductDto dto);
        Task RemoveProductSupplierAsync(int id);
    }

    public class ProductCatalogService : IProductCatalogService
    {
        private const int MaxCategoryDepth = 5;
        private readonly IPurchaseInventoryUnitOfWork _uow;
        private readonly IPurchaseInventoryUserContext _user;
        private readonly SupplierLookup _suppliers;
        private readonly ISalesAccountingGateway? _salesAccounting;

        // Suppliers come from this module's supplier directory (prospects included). The sales VAT codes come from Accounting, if present.
        public ProductCatalogService(IPurchaseInventoryUnitOfWork uow, IPurchaseInventoryUserContext user, ISalesAccountingGateway? salesAccounting = null)
        {
            _uow = uow;
            _user = user;
            _suppliers = new SupplierLookup(uow);
            _salesAccounting = salesAccounting;
        }

        public async Task<IReadOnlyList<SalesTaxCodeDto>> ListSalesVatCodesAsync() =>
            _salesAccounting is null ? Array.Empty<SalesTaxCodeDto>() : await _salesAccounting.ListSalesTaxCodesAsync();

        public bool SuppliersAvailable => true;

        private void RequireManage() => Require(PurchaseInventoryPermissions.ProductManage);

        private void Require(string permission)
        {
            if (!_user.HasPermission(permission)) throw new PiDomainException("You do not have permission to do this.");
        }

        private static string Code(string? code, string what, int max)
        {
            var c = (code ?? "").Trim().ToUpperInvariant();
            if (c.Length == 0 || c.Length > max) throw new PiDomainException($"{what} code is required (up to {max} characters).");
            return c;
        }

        private static string Name(string? name, string what, int max)
        {
            var n = (name ?? "").Trim();
            if (n.Length == 0 || n.Length > max) throw new PiDomainException($"{what} name is required (up to {max} characters).");
            return n;
        }

        // ---------------------------------------------------------------- units

        public async Task<List<UnitOfMeasureDto>> ListUnitsAsync(bool activeOnly = false)
        {
            var q = _uow.UnitsOfMeasure.Query().AsNoTracking().Where(u => !u.IsDeleted);
            if (activeOnly) q = q.Where(u => u.IsActive);
            return await q.OrderBy(u => u.Code)
                .Select(u => new UnitOfMeasureDto { Id = u.Id, Code = u.Code, Name = u.Name, IsActive = u.IsActive }).ToListAsync();
        }

        public async Task<int> SaveUnitAsync(UnitOfMeasureDto dto)
        {
            RequireManage();
            var code = Code(dto.Code, "Unit", 20);
            var name = Name(dto.Name, "Unit", 60);
            if (await _uow.UnitsOfMeasure.ExistsAsync(u => u.Code == code && u.Id != dto.Id && !u.IsDeleted))
                throw new PiDomainException($"The unit '{code}' already exists.");

            UnitOfMeasure unit;
            if (dto.Id == 0)
            {
                unit = new UnitOfMeasure { CreatedBy = _user.UserName };
                await _uow.UnitsOfMeasure.AddAsync(unit);
            }
            else
            {
                unit = await _uow.UnitsOfMeasure.GetByIdAsync(dto.Id) ?? throw new PiDomainException("The unit was not found.");
                unit.UpdatedBy = _user.UserName;
                unit.UpdatedAt = DateTime.UtcNow;
            }
            unit.Code = code; unit.Name = name; unit.IsActive = dto.IsActive;
            await _uow.SaveChangesAsync();
            return unit.Id;
        }

        // ----------------------------------------------------------- categories

        public async Task<List<CategoryDto>> ListCategoriesAsync(bool activeOnly = false)
        {
            var rows = await _uow.ProductCategories.Query().AsNoTracking().Where(c => !c.IsDeleted).ToListAsync();
            var counts = await _uow.Products.Query().AsNoTracking().Where(p => !p.IsDeleted)
                .GroupBy(p => p.CategoryId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            var byParent = rows.ToLookup(c => c.ParentId);
            var byId = rows.ToDictionary(c => c.Id);
            var result = new List<CategoryDto>();

            void Walk(int? parent, int depth)
            {
                foreach (var c in byParent[parent].OrderBy(x => x.Code))
                {
                    if (!activeOnly || c.IsActive)
                    {
                        result.Add(new CategoryDto
                        {
                            Id = c.Id, Code = c.Code, Name = c.Name, ParentId = c.ParentId, Depth = depth, IsActive = c.IsActive,
                            ParentName = c.ParentId is int pid && byId.TryGetValue(pid, out var p) ? p.Name : null,
                            ProductCount = counts.TryGetValue(c.Id, out var n) ? n : 0
                        });
                        Walk(c.Id, depth + 1);
                    }
                }
            }
            Walk(null, 0);
            return result;
        }

        public async Task<CategoryDto?> GetCategoryAsync(int id)
        {
            var c = await _uow.ProductCategories.Query().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            return c is null ? null : new CategoryDto { Id = c.Id, Code = c.Code, Name = c.Name, ParentId = c.ParentId, IsActive = c.IsActive };
        }

        public async Task<int> SaveCategoryAsync(CategoryDto dto)
        {
            RequireManage();
            var code = Code(dto.Code, "Category", 30);
            var name = Name(dto.Name, "Category", 100);
            if (await _uow.ProductCategories.ExistsAsync(c => c.Code == code && c.Id != dto.Id && !c.IsDeleted))
                throw new PiDomainException($"The category code '{code}' already exists.");

            var all = await _uow.ProductCategories.Query().AsNoTracking().Where(c => !c.IsDeleted).ToDictionaryAsync(c => c.Id, c => c.ParentId);
            if (dto.ParentId is int parentId)
            {
                if (!all.ContainsKey(parentId)) throw new PiDomainException("The parent category was not found.");
                // The new parent must not be the category itself or one of its descendants, and the tree must stay shallow.
                var depth = 1;
                for (int? cur = parentId; cur is not null; cur = all.GetValueOrDefault(cur.Value), depth++)
                {
                    if (dto.Id != 0 && cur == dto.Id) throw new PiDomainException("A category cannot be moved under itself.");
                    if (depth > MaxCategoryDepth) throw new PiDomainException($"Categories can be at most {MaxCategoryDepth} levels deep.");
                }
            }

            ProductCategory cat;
            if (dto.Id == 0)
            {
                cat = new ProductCategory { CreatedBy = _user.UserName };
                await _uow.ProductCategories.AddAsync(cat);
            }
            else
            {
                cat = await _uow.ProductCategories.GetByIdAsync(dto.Id) ?? throw new PiDomainException("The category was not found.");
                cat.UpdatedBy = _user.UserName;
                cat.UpdatedAt = DateTime.UtcNow;
            }
            cat.Code = code; cat.Name = name; cat.ParentId = dto.ParentId; cat.IsActive = dto.IsActive;
            await _uow.SaveChangesAsync();
            return cat.Id;
        }

        public async Task SetCategoryActiveAsync(int id, bool active)
        {
            RequireManage();
            var cat = await _uow.ProductCategories.GetByIdAsync(id) ?? throw new PiDomainException("The category was not found.");
            if (!active)
            {
                if (await _uow.ProductCategories.ExistsAsync(c => c.ParentId == id && c.IsActive && !c.IsDeleted))
                    throw new PiDomainException("Deactivate the sub-categories first.");
                if (await _uow.Products.ExistsAsync(p => p.CategoryId == id && p.IsActive && !p.IsDeleted))
                    throw new PiDomainException("This category still has active products. Move or deactivate them first.");
            }
            cat.IsActive = active;
            cat.UpdatedBy = _user.UserName;
            cat.UpdatedAt = DateTime.UtcNow;
            await _uow.SaveChangesAsync();
        }

        // ------------------------------------------------------------- products

        private static ProductDto Map(Product p, int supplierCount = 0) => new()
        {
            Id = p.Id, Code = p.Code, Name = p.Name, Description = p.Description,
            CategoryId = p.CategoryId, CategoryName = p.Category?.Name,
            UnitOfMeasureId = p.UnitOfMeasureId, UnitCode = p.UnitOfMeasure?.Code,
            IsStocked = p.IsStocked, ReorderLevel = p.ReorderLevel,
            PurchasePrice = p.PurchasePrice, SalePrice = p.SalePrice, Barcode = p.Barcode,
            IsService = p.IsService, PriceIncludesVat = p.PriceIncludesVat, SalesVatCodeId = p.SalesVatCodeId,
            IsActive = p.IsActive, SupplierCount = supplierCount
        };

        public async Task<List<ProductDto>> ListProductsAsync(string? term, int? categoryId, bool activeOnly = false)
        {
            var q = _uow.Products.Query().AsNoTracking().Include(p => p.Category).Include(p => p.UnitOfMeasure).Where(p => !p.IsDeleted);
            if (activeOnly) q = q.Where(p => p.IsActive);
            if (categoryId is int cid)
            {
                // A category includes its sub-categories.
                var cats = await _uow.ProductCategories.Query().AsNoTracking().Where(c => !c.IsDeleted).Select(c => new { c.Id, c.ParentId }).ToListAsync();
                var ids = new HashSet<int> { cid };
                bool grew;
                do
                {
                    grew = false;
                    foreach (var c in cats)
                        if (c.ParentId is int pid && ids.Contains(pid) && ids.Add(c.Id)) grew = true;
                } while (grew);
                q = q.Where(p => ids.Contains(p.CategoryId));
            }
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                q = q.Where(p => p.Name.Contains(t) || p.Code.Contains(t) || (p.Barcode != null && p.Barcode.Contains(t)));
            }
            var rows = await q.OrderBy(p => p.Code).Take(1000).ToListAsync();
            var counts = await _uow.SupplierProducts.Query().AsNoTracking().Where(s => !s.IsDeleted && s.IsActive)
                .GroupBy(s => s.ProductId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            return rows.Select(p => Map(p, counts.GetValueOrDefault(p.Id))).ToList();
        }

        public async Task<ProductDto?> GetProductAsync(int id)
        {
            var p = await _uow.Products.Query().AsNoTracking().Include(x => x.Category).Include(x => x.UnitOfMeasure)
                .FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            return p is null ? null : Map(p);
        }

        public async Task<int> SaveProductAsync(ProductDto dto)
        {
            RequireManage();
            var code = Code(dto.Code, "Product", 40);
            var name = Name(dto.Name, "Product", 150);
            if (dto.Description?.Length > 500) throw new PiDomainException("The description can be up to 500 characters.");
            var barcode = string.IsNullOrWhiteSpace(dto.Barcode) ? null : dto.Barcode.Trim();
            if (barcode?.Length > 50) throw new PiDomainException("The barcode can be up to 50 characters.");
            if (dto.PurchasePrice < 0 || dto.SalePrice < 0) throw new PiDomainException("Prices cannot be negative.");
            if (dto.ReorderLevel < 0) throw new PiDomainException("The reorder level cannot be negative.");
            if (dto.IsService && dto.IsStocked) throw new PiDomainException("A service is never stocked: untick \"Stocked item\".");
            if (dto.SalesVatCodeId is int vatId && _salesAccounting is not null
                && !(await _salesAccounting.ListSalesTaxCodesAsync()).Any(t => t.Id == vatId))
                throw new PiDomainException("The sales VAT code is not an active output VAT code.");

            var category = await _uow.ProductCategories.GetByIdAsync(dto.CategoryId);
            if (category is null || category.IsDeleted) throw new PiDomainException("Choose a category.");
            var unit = await _uow.UnitsOfMeasure.GetByIdAsync(dto.UnitOfMeasureId);
            if (unit is null || unit.IsDeleted) throw new PiDomainException("Choose a unit of measure.");

            if (await _uow.Products.ExistsAsync(p => p.Code == code && p.Id != dto.Id && !p.IsDeleted))
                throw new PiDomainException($"The product code '{code}' already exists.");
            if (barcode is not null && await _uow.Products.ExistsAsync(p => p.Barcode == barcode && p.Id != dto.Id && !p.IsDeleted))
                throw new PiDomainException($"The barcode '{barcode}' belongs to another product.");

            Product product;
            var now = DateTime.Today;
            if (dto.Id == 0)
            {
                if (!category.IsActive || !unit.IsActive) throw new PiDomainException("The category and the unit must be active.");
                product = new Product { CreatedBy = _user.UserName };
                await _uow.Products.AddAsync(product);
                if (dto.PurchasePrice > 0) product.Prices.Add(NewPrice(PriceKind.Purchase, dto.PurchasePrice, now, "Initial price"));
                if (dto.SalePrice > 0) product.Prices.Add(NewPrice(PriceKind.Sale, dto.SalePrice, now, "Initial price"));
            }
            else
            {
                product = await _uow.Products.GetByIdAsync(dto.Id) ?? throw new PiDomainException("The product was not found.");
                // Stock already recorded would be meaningless if these changed under it.
                if ((product.IsStocked != dto.IsStocked || product.UnitOfMeasureId != dto.UnitOfMeasureId)
                    && await _uow.StockMovements.ExistsAsync(m => m.ProductId == dto.Id))
                    throw new PiDomainException("This product has stock history, so its unit and its stocked setting cannot change.");
                product.UpdatedBy = _user.UserName;
                product.UpdatedAt = DateTime.UtcNow;
                if (product.PurchasePrice != dto.PurchasePrice)
                    await _uow.ProductPrices.AddAsync(NewPrice(PriceKind.Purchase, dto.PurchasePrice, now, "Changed on the product screen", product.Id));
                if (product.SalePrice != dto.SalePrice || product.PriceIncludesVat != dto.PriceIncludesVat)
                    await _uow.ProductPrices.AddAsync(NewPrice(PriceKind.Sale, dto.SalePrice, now,
                        product.PriceIncludesVat != dto.PriceIncludesVat ? (dto.PriceIncludesVat ? "Now including VAT" : "Now before VAT") : "Changed on the product screen", product.Id));
            }
            product.Code = code; product.Name = name; product.Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim();
            product.CategoryId = dto.CategoryId; product.UnitOfMeasureId = dto.UnitOfMeasureId;
            product.IsStocked = dto.IsStocked; product.ReorderLevel = dto.IsStocked ? dto.ReorderLevel : 0;
            product.PurchasePrice = dto.PurchasePrice; product.SalePrice = dto.SalePrice;
            product.Barcode = barcode; product.IsActive = dto.IsActive;
            product.IsService = dto.IsService; product.PriceIncludesVat = dto.PriceIncludesVat; product.SalesVatCodeId = dto.SalesVatCodeId;
            await _uow.SaveChangesAsync();
            return product.Id;
        }

        private ProductPrice NewPrice(PriceKind kind, decimal amount, DateTime from, string note, int productId = 0) =>
            new() { ProductId = productId, Kind = kind, Amount = amount, EffectiveFrom = from, Note = note, CreatedBy = _user.UserName };

        public async Task SetProductActiveAsync(int id, bool active)
        {
            RequireManage();
            var p = await _uow.Products.GetByIdAsync(id) ?? throw new PiDomainException("The product was not found.");
            p.IsActive = active;
            p.UpdatedBy = _user.UserName;
            p.UpdatedAt = DateTime.UtcNow;
            await _uow.SaveChangesAsync();
        }

        public async Task<List<ProductPriceDto>> GetPriceHistoryAsync(int productId)
        {
            return await _uow.ProductPrices.Query().AsNoTracking().Where(x => x.ProductId == productId && !x.IsDeleted)
                .OrderByDescending(x => x.EffectiveFrom).ThenByDescending(x => x.Id)
                .Select(x => new ProductPriceDto { Kind = x.Kind, Amount = x.Amount, EffectiveFrom = x.EffectiveFrom, Note = x.Note, ChangedBy = x.CreatedBy })
                .ToListAsync();
        }

        // ------------------------------------------------------ product <-> supplier

        public async Task<List<SupplierOptionDto>> SearchSuppliersAsync(string? term)
        {
            return await _suppliers.OptionsAsync(term, take: 50);
        }

        public async Task<List<SupplierProductDto>> ListProductSuppliersAsync(int productId)
        {
            var rows = await _uow.SupplierProducts.Query().AsNoTracking()
                .Where(s => s.ProductId == productId && !s.IsDeleted).OrderByDescending(s => s.IsPreferred).ThenBy(s => s.Id).ToListAsync();
            return await WithSupplierNamesAsync(rows);
        }

        public async Task<List<SupplierProductDto>> ListSupplierProductsAsync(int supplierId)
        {
            var rows = await _uow.SupplierProducts.Query().AsNoTracking().Include(s => s.Product)
                .Where(s => s.SupplierId == supplierId && !s.IsDeleted).OrderBy(s => s.Product!.Code).ToListAsync();
            return await WithSupplierNamesAsync(rows);
        }

        private async Task<List<SupplierProductDto>> WithSupplierNamesAsync(List<SupplierProduct> rows)
        {
            var names = new Dictionary<int, SupplierRef>();
            if (rows.Count > 0)
                foreach (var s in await _suppliers.GetByIdsAsync(rows.Select(r => r.SupplierId))) names[s.Id] = s;
            return rows.Select(r => new SupplierProductDto
            {
                Id = r.Id, ProductId = r.ProductId, SupplierId = r.SupplierId, ProductCode = r.Product?.Code, ProductName = r.Product?.Name,
                SupplierCode = names.GetValueOrDefault(r.SupplierId)?.Code, SupplierName = names.GetValueOrDefault(r.SupplierId)?.Name ?? $"Supplier #{r.SupplierId}",
                SupplierSku = r.SupplierSku, LastPrice = r.LastPrice, LastPriceDate = r.LastPriceDate,
                LeadTimeDays = r.LeadTimeDays, MinOrderQuantity = r.MinOrderQuantity, IsPreferred = r.IsPreferred
            }).ToList();
        }

        public async Task<int> SaveProductSupplierAsync(SupplierProductDto dto)
        {
            RequireManage();
            if (dto.LastPrice < 0 || dto.LeadTimeDays < 0 || dto.MinOrderQuantity < 0) throw new PiDomainException("Price, lead time and minimum quantity cannot be negative.");
            if (dto.SupplierSku?.Length > 60) throw new PiDomainException("The supplier SKU can be up to 60 characters.");
            if (await _uow.Products.GetByIdAsync(dto.ProductId) is null) throw new PiDomainException("The product was not found.");

            SupplierProduct link;
            if (dto.Id == 0)
            {
                var supplier = await _suppliers.GetByIdAsync(dto.SupplierId);
                if (supplier is null) throw new PiDomainException("Choose a supplier.");
                if (!supplier.IsActive) throw new PiDomainException("This supplier is inactive.");
                if (await _uow.SupplierProducts.ExistsAsync(s => s.ProductId == dto.ProductId && s.SupplierId == dto.SupplierId && !s.IsDeleted))
                    throw new PiDomainException("This supplier is already linked to the product.");
                link = new SupplierProduct { ProductId = dto.ProductId, SupplierId = dto.SupplierId, CreatedBy = _user.UserName };
                await _uow.SupplierProducts.AddAsync(link);
            }
            else
            {
                link = await _uow.SupplierProducts.GetByIdAsync(dto.Id) ?? throw new PiDomainException("The supplier link was not found.");
                link.UpdatedBy = _user.UserName;
                link.UpdatedAt = DateTime.UtcNow;
            }

            if (link.LastPrice != dto.LastPrice) link.LastPriceDate = dto.LastPrice > 0 ? DateTime.Today : null;
            link.SupplierSku = string.IsNullOrWhiteSpace(dto.SupplierSku) ? null : dto.SupplierSku.Trim();
            link.LastPrice = dto.LastPrice; link.LeadTimeDays = dto.LeadTimeDays; link.MinOrderQuantity = dto.MinOrderQuantity;

            if (dto.IsPreferred)
            {
                // One preferred supplier per product.
                var others = await _uow.SupplierProducts.Query().Where(s => s.ProductId == dto.ProductId && s.IsPreferred && s.Id != link.Id && !s.IsDeleted).ToListAsync();
                foreach (var o in others) o.IsPreferred = false;
            }
            link.IsPreferred = dto.IsPreferred;
            await _uow.SaveChangesAsync();
            return link.Id;
        }

        public async Task RemoveProductSupplierAsync(int id)
        {
            RequireManage();
            var link = await _uow.SupplierProducts.GetByIdAsync(id) ?? throw new PiDomainException("The supplier link was not found.");
            link.IsDeleted = true;
            link.IsPreferred = false;
            link.UpdatedBy = _user.UserName;
            link.UpdatedAt = DateTime.UtcNow;
            await _uow.SaveChangesAsync();
        }
    }
}
