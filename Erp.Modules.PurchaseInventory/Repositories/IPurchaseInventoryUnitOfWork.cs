using Erp.Core.Interfaces;
using Erp.Modules.PurchaseInventory.Entities;

namespace Erp.Modules.PurchaseInventory.Repositories
{
    public interface IPurchaseInventoryUnitOfWork : IUnitOfWork
    {
        IGenericRepository<UnitOfMeasure> UnitsOfMeasure { get; }
        IGenericRepository<ProductCategory> ProductCategories { get; }
        IGenericRepository<Product> Products { get; }
        IGenericRepository<ProductPrice> ProductPrices { get; }
        IGenericRepository<SupplierProduct> SupplierProducts { get; }
        IGenericRepository<Supplier> Suppliers { get; }
        IGenericRepository<Rfq> Rfqs { get; }
        IGenericRepository<PiSequence> PiSequences { get; }
        IGenericRepository<PurchaseRequisition> Requisitions { get; }
        IGenericRepository<PurchaseOrder> PurchaseOrders { get; }
        IGenericRepository<Warehouse> Warehouses { get; }
        IGenericRepository<GoodsReceipt> GoodsReceipts { get; }
        IGenericRepository<StockBalance> StockBalances { get; }
        IGenericRepository<StockMovement> StockMovements { get; }
        IGenericRepository<StockIssue> StockIssues { get; }
        IGenericRepository<StockAdjustment> StockAdjustments { get; }
        IGenericRepository<SupplierInvoice> SupplierInvoices { get; }
        IGenericRepository<SupplierPayment> SupplierPayments { get; }
        IGenericRepository<PostingSettings> PostingSettings { get; }
        IGenericRepository<DirectPurchase> DirectPurchases { get; }
    }
}
