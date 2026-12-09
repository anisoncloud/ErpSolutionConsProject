using Erp.Core.Contracts.Accounting;

namespace Erp.Modules.Sales.Services
{
    /// <summary>
    /// Which accounts each sales event debits and credits. Pure, so it can be tested.
    /// Delivery: Dr cost of goods sold, Cr inventory (its reversal the opposite). Negative-stock correction: cost of goods sold against
    /// inventory, either way. Invoices and receipts are added with them (slices 5b, 5c).
    /// </summary>
    public static class SalesPostingBuilder
    {
        /// <summary>Collects signed amounts per account (positive = debit) and turns them into balanced journal lines.</summary>
        public static List<SystemVoucherLine> Lines(params (string Account, decimal Amount)[] entries) =>
            entries.GroupBy(e => e.Account, StringComparer.OrdinalIgnoreCase)
                .Select(g => (Account: g.Key, Amount: g.Sum(e => e.Amount)))
                .Where(e => e.Amount != 0)
                .Select(e => new SystemVoucherLine(e.Account, Math.Max(e.Amount, 0), Math.Max(-e.Amount, 0)))
                .ToList();

        /// <param name="cost">Positive for goods delivered (or more cost), negative for a reversal (or less cost).</param>
        public static List<SystemVoucherLine> CostOfSales(string costOfSalesAccount, string inventoryAccount, decimal cost) =>
            Lines((costOfSalesAccount, cost), (inventoryAccount, -cost));
    }
}
