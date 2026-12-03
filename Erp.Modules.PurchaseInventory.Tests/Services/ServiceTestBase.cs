using Erp.Core.Contracts.Accounting;
using Erp.Infrastructure.Data;
using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Security;
using Erp.Modules.PurchaseInventory.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace Erp.Modules.PurchaseInventory.Tests.Services
{
    /// <summary>
    /// The real services and the real UnitOfWork on EF's in-memory database, one database per test, a fresh context per
    /// service (as a web request has). The in-memory provider has no transactions, row versions or unique indexes, so
    /// rollback and concurrency are not covered here.
    /// </summary>
    public abstract class ServiceTestBase
    {
        protected static readonly DateTime Today = DateTime.Today;
        protected const int SupplierId = 7, OtherSupplierId = 8;

        protected readonly DbContextOptions<AppDbContext> Options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;

        protected readonly int ProductId, ServiceId, WarehouseId, CategoryId, UnitId;

        protected ServiceTestBase()
        {
            using var db = Db();
            var unit = new UnitOfMeasure { Code = "PCS", Name = "Piece" };
            var category = new ProductCategory { Code = "G", Name = "General" };
            var goods = new Product { Code = "A", Name = "Goods", Category = category, UnitOfMeasure = unit, IsStocked = true, PurchasePrice = 5 };
            var service = new Product { Code = "S", Name = "Service", Category = category, UnitOfMeasure = unit, IsStocked = false, PurchasePrice = 100 };
            var warehouse = new Warehouse { Code = "MAIN", Name = "Main" };
            db.AddRange(goods, service, warehouse);
            db.SaveChanges();
            (ProductId, ServiceId, WarehouseId, CategoryId, UnitId) = (goods.Id, service.Id, warehouse.Id, category.Id, unit.Id);
        }

        protected AppDbContext Db() => new(Options);
        protected UnitOfWork Uow() => new(Db());
        protected static TestUser As(string name, params string[] denied) => new(name, denied);

        protected ProductCatalogService Catalog(TestUser? user = null, bool suppliers = true) =>
            new(Uow(), user ?? As("buyer"), suppliers ? new FakeSuppliers() : null);
        protected ProcurementService Procurement(TestUser? user = null) => new(Uow(), user ?? As("buyer"), new FakeSuppliers());
        protected PurchasingService Purchasing(TestUser? user = null) => new(Uow(), user ?? As("buyer"), new FakeSuppliers());
        protected ReceivingService Receiving(TestUser? user = null) => new(Uow(), user ?? As("store"));
        protected InventoryService Inventory() => new(Uow(), As("store"));
        protected StockDocumentService Documents(TestUser? user = null) => new(Uow(), user ?? As("store"));
        protected StockReportService Reports() => new(Uow());

        protected static async Task Refused(Func<Task> action, string? contains = null)
        {
            var ex = await Assert.ThrowsAsync<PiDomainException>(action);
            if (contains is not null) Assert.Contains(contains, ex.Message);
        }

        /// <summary>An approved order for 10 goods at 5 and one service at 100.</summary>
        protected async Task<int> ApprovedOrderAsync()
        {
            var id = await Purchasing().SaveOrderAsync(new OrderEditDto
            {
                SupplierId = SupplierId, ExpectedDate = Today, PaymentTermsDays = 30,
                Lines =
                {
                    new OrderLineEditDto { ProductId = ProductId, Quantity = 10, UnitPrice = 5 },
                    new OrderLineEditDto { ProductId = ServiceId, Quantity = 1, UnitPrice = 100 }
                }
            });
            await Purchasing().SubmitOrderAsync(id);
            await Purchasing(As("boss")).ApproveOrderAsync(id);
            return id;
        }

        /// <summary>Records and inspects a delivery. Posting is left to the caller.</summary>
        protected async Task<int> InspectedReceiptAsync(int orderId, decimal delivered, decimal accepted, bool withService = false)
        {
            var form = await Receiving().NewForOrderAsync(orderId);
            form.WarehouseId = WarehouseId;
            var products = (await Purchasing().GetOrderAsync(orderId))!.Lines.ToDictionary(l => l.Id, l => l.ProductId);
            foreach (var l in form.Lines) l.DeliveredQuantity = products[l.OrderLineId] == ProductId ? delivered : withService ? 1 : 0;
            var id = await Receiving().SaveAsync(form);
            var saved = (await Receiving().GetAsync(id))!;
            await Receiving().InspectAsync(new InspectionDto
            {
                Id = id,
                Lines = saved.Lines.Select(l => new InspectionLineDto
                {
                    LineId = l.Id, AcceptedQuantity = l.ProductId == ProductId ? accepted : l.DeliveredQuantity, RejectionReason = "damaged"
                }).ToList()
            });
            return id;
        }

        protected async Task<int> PostedReceiptAsync(int orderId, decimal quantity, bool withService = false)
        {
            var id = await InspectedReceiptAsync(orderId, quantity, quantity, withService);
            await Receiving().PostAsync(id);
            return id;
        }

        protected async Task<(decimal Quantity, decimal Value)> HeldAsync()
        {
            var balance = (await Inventory().ListBalancesAsync(WarehouseId, null)).SingleOrDefault();
            return balance is null ? (0m, 0m) : (balance.Quantity, balance.Value);
        }
    }

    /// <summary>Holds every permission except self-approval and those listed.</summary>
    public class TestUser : IPurchaseInventoryUserContext
    {
        private readonly string[] _denied;
        public TestUser(string name, string[] denied) { UserName = name; _denied = denied; }
        public string? UserName { get; }
        public bool HasPermission(string permission) => permission != PurchaseInventoryPermissions.SelfApprove && !_denied.Contains(permission);
    }

    public class FakeSuppliers : ISupplierQuery
    {
        private static readonly SupplierLookupDto[] All =
        {
            new(7, "S7", "Seven Traders", null, null, null, 30, true),
            new(8, "S8", "Eight Supplies", null, null, null, 15, true)
        };

        public Task<SupplierLookupDto?> GetByIdAsync(int supplierId, CancellationToken ct = default) =>
            Task.FromResult(All.FirstOrDefault(s => s.Id == supplierId));
        public Task<IReadOnlyList<SupplierLookupDto>> SearchAsync(string? term, bool activeOnly, int take, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<SupplierLookupDto>>(All.Take(take).ToList());
        public Task<IReadOnlyList<SupplierLookupDto>> GetByIdsAsync(IEnumerable<int> ids, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<SupplierLookupDto>>(All.Where(s => ids.Contains(s.Id)).ToList());
    }
}
