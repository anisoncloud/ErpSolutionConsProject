using Erp.Core.Interfaces;
using Erp.Modules.Sales.Entities;

namespace Erp.Modules.Sales.Repositories
{
    public interface ISalesUnitOfWork : IUnitOfWork
    {
        IGenericRepository<SalesSettings> SalesSettings { get; }
        IGenericRepository<SalesSequence> SalesSequences { get; }
        IGenericRepository<Customer> Customers { get; }
        IGenericRepository<CustomerPrice> CustomerPrices { get; }
        IGenericRepository<Quotation> Quotations { get; }
        IGenericRepository<SalesOrder> SalesOrders { get; }
        IGenericRepository<Delivery> Deliveries { get; }
        IGenericRepository<SalesInvoice> SalesInvoices { get; }
        IGenericRepository<CustomerReceipt> CustomerReceipts { get; }
        IGenericRepository<SalesReturn> SalesReturns { get; }
        IGenericRepository<CreditNote> CreditNotes { get; }
        IGenericRepository<PosTerminal> PosTerminals { get; }
        IGenericRepository<PosSession> PosSessions { get; }
        IGenericRepository<PosSale> PosSales { get; }
        IGenericRepository<PosReturn> PosReturns { get; }
    }
}
