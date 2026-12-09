using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Sales.Services
{
    /// <summary>
    /// What a customer would owe or have committed, against their credit limit (0 = no limit): unpaid invoices and till credit sales, less
    /// advances and credits not used yet, plus what open approved orders still have to invoice, plus the new order or sale. Used when an order
    /// is approved and when the till sells on credit; over the limit is refused or allowed with a warning, by the Sales setting.
    /// </summary>
    internal static class CreditCheck
    {
        /// <summary>Null within the limit; the warning when allowed over it. Throws when the setting blocks.</summary>
        public static async Task<string?> CheckAsync(ISalesUnitOfWork uow, Customer customer, decimal amount, string what, int? excludeOrderId = null)
        {
            if (customer.CreditLimit <= 0) return null;
            var open = new[] { SalesOrderStatus.Approved, SalesOrderStatus.PartiallyDelivered, SalesOrderStatus.Delivered };
            var orders = await uow.SalesOrders.Query().AsNoTracking()
                .Where(x => x.CustomerId == customer.Id && x.Id != excludeOrderId && !x.IsDeleted && open.Contains(x.Status))
                .Select(x => new { x.Id, x.Total }).ToListAsync();
            var invoices = await uow.SalesInvoices.Query().AsNoTracking()
                .Where(i => i.CustomerId == customer.Id && !i.IsDeleted && i.Status == SalesInvoiceStatus.Posted)
                .ToListAsync();
            var invoicedByOrder = invoices.GroupBy(i => i.SalesOrderId).ToDictionary(g => g.Key, g => g.Sum(i => i.Total));
            var committed = orders.Sum(o => Math.Max(0, o.Total - invoicedByOrder.GetValueOrDefault(o.Id)));
            var receipts = await uow.CustomerReceipts.Query().AsNoTracking().Include(r => r.Allocations)
                .Where(r => r.CustomerId == customer.Id && !r.IsDeleted && r.Status == CustomerReceiptStatus.Posted).ToListAsync();
            // Money received and credit given, not matched yet (advances and customer credit), reduce what the customer owes.
            var credits = await uow.CreditNotes.Query().AsNoTracking().Include(c => c.Allocations)
                .Where(c => c.CustomerId == customer.Id && !c.IsDeleted && c.Status == CreditStatus.Approved).ToListAsync();
            // Till sales on credit, less what returns took off. Receipts are matched to them in Accounting, so Sales counts them as advances.
            var tillCredit = await uow.PosSales.Query().AsNoTracking().Include(s => s.Payments)
                .Where(s => s.CustomerId == customer.Id && !s.IsDeleted && s.Payments.Any(p => p.Method == PosPaymentMethod.Credit)).ToListAsync();
            var unpaid = invoices.Sum(i => i.Unpaid) + tillCredit.Sum(s => s.CreditLeft) - receipts.Sum(r => r.Unallocated) - credits.Sum(c => c.Unallocated);
            var exposure = unpaid + committed + amount;
            if (exposure <= customer.CreditLimit) return null;

            var message = $"{customer.Name}'s credit limit is {customer.CreditLimit:N2}; unpaid invoices less advances and credits are {unpaid:N2}, open orders not invoiced yet "
                          + $"{committed:N2}, and this {what} is {amount:N2}.";
            var settings = await uow.SalesSettings.Query().AsNoTracking().FirstOrDefaultAsync() ?? new SalesSettings();
            if (settings.CreditLimitAction == CreditLimitAction.Block) throw new SalesDomainException(message + $" The {what} is over the limit and was refused.");
            return message + (what == "order" ? " Approved over the limit." : " Sold over the limit.");
        }
    }
}
