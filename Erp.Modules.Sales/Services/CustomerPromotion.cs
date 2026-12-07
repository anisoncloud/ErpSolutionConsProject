using Erp.Core.Contracts.Accounting;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Sales.Services
{
    /// <summary>
    /// Turns a prospect into a customer by giving it an Accounting customer party. Called by the documents that make someone a customer
    /// (a confirmed order, a credit invoice, a POS credit sale) inside their own transaction, so a refusal by Accounting undoes them.
    /// </summary>
    public static class CustomerPromotion
    {
        public static SalesCustomerPartyRequest Request(Customer c)
        {
            var contact = c.PrimaryContact;
            return new SalesCustomerPartyRequest(c.Id, c.CrmCompanyId, c.Code, c.Name, contact?.Name, c.Phone ?? contact?.Phone,
                c.Email ?? contact?.Email, c.Address, c.Tin, c.Bin, c.CreditLimit, c.PaymentTermsDays, c.IsActive);
        }

        /// <summary>The Accounting party id, or null when Accounting is not available.</summary>
        public static async Task<int?> EnsureAsync(ISalesUnitOfWork uow, ISalesCustomerPartyService? accounting, int customerId, string? by)
        {
            var customer = await uow.Customers.Query().Include(c => c.Contacts).FirstOrDefaultAsync(c => c.Id == customerId && !c.IsDeleted)
                           ?? throw new SalesDomainException("The customer was not found in the customer directory.");
            if (customer.IsWalkIn) throw new SalesDomainException("The walk-in customer can only buy for cash. Choose or add a named customer.");
            if (customer.AccountingPartyId is int known) return known;
            if (!customer.IsActive) throw new SalesDomainException($"{customer.Name} is inactive. Activate the customer first.");
            if (accounting is null) return null;

            int partyId;
            try { partyId = await accounting.EnsureAsync(Request(customer)); }
            catch (AccountingRejectedException ex) { throw new SalesDomainException($"{customer.Name} could not be added as a customer in Accounting: {ex.Message}"); }
            customer.MarkCustomer(partyId, DateTime.UtcNow, by);
            await uow.SaveChangesAsync();
            return partyId;
        }
    }
}
