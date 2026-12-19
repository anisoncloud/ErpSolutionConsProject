using Erp.Core.Contracts.Accounting;
using Erp.Modules.PurchaseInventory.Entities;

namespace Erp.Modules.PurchaseInventory.Services
{
    /// <summary>
    /// Which accounts each stock event and invoice debits and credits. Pure, so it can be tested.
    /// Receipt: Dr inventory (stocked) and non-stock, Cr received-not-invoiced. Issue: Dr consumption, Cr inventory.
    /// Adjustment: inventory against the adjustment account. Invoice: Dr received-not-invoiced (and variance), Cr supplier.
    /// </summary>
    public static class PostingBuilder
    {
        /// <summary>Collects signed amounts per account (positive = debit) and turns them into balanced journal lines.</summary>
        private static List<SystemVoucherLine> Lines(params (string Account, decimal Amount)[] entries) =>
            entries.GroupBy(e => e.Account, StringComparer.OrdinalIgnoreCase)
                .Select(g => (Account: g.Key, Amount: g.Sum(e => e.Amount)))
                .Where(e => e.Amount != 0)
                .Select(e => new SystemVoucherLine(e.Account, Math.Max(e.Amount, 0), Math.Max(-e.Amount, 0)))
                .ToList();

        public static List<SystemVoucherLine> Receipt(PostingSettings s, decimal stockValue, decimal nonStockValue) =>
            Lines((s.InventoryAccount, stockValue), (s.NonStockAccount, nonStockValue), (s.GrniAccount, -(stockValue + nonStockValue)));

        /// <summary>
        /// Undoes a receipt. Stock may leave at another value than it came in at (see StockBalance.TakeBack); that difference
        /// goes to the variance account so that received-not-invoiced is cleared exactly.
        /// </summary>
        public static List<SystemVoucherLine> ReceiptReversal(PostingSettings s, decimal receivedStockValue, decimal removedStockValue, decimal nonStockValue) =>
            Lines((s.GrniAccount, receivedStockValue + nonStockValue), (s.InventoryAccount, -removedStockValue),
                (s.NonStockAccount, -nonStockValue), (s.PriceVarianceAccount, removedStockValue - receivedStockValue));

        /// <param name="value">Positive for an issue, negative for its reversal.</param>
        public static List<SystemVoucherLine> Issue(PostingSettings s, decimal value) =>
            Lines((s.ConsumptionAccount, value), (s.InventoryAccount, -value));

        public static List<SystemVoucherLine> Adjustment(PostingSettings s, decimal added, decimal removed) =>
            Lines((s.InventoryAccount, added), (s.AdjustmentAccount, -added), (s.AdjustmentAccount, removed), (s.InventoryAccount, -removed));

        /// <summary>A direct purchase paid at once: Dr inventory (stocked) and non-stock, Cr the cash or bank account.</summary>
        public static List<SystemVoucherLine> DirectPurchaseCash(PostingSettings s, decimal stockValue, decimal nonStockValue, string cashAccount) =>
            Lines((s.InventoryAccount, stockValue), (s.NonStockAccount, nonStockValue), (cashAccount, -(stockValue + nonStockValue)));

        /// <summary>A direct purchase on credit: the debit lines of a purchase voucher; Accounting credits the supplier.</summary>
        public static List<PurchaseVoucherLine> DirectPurchaseCredit(PostingSettings s, decimal stockValue, decimal nonStockValue)
        {
            var lines = new List<PurchaseVoucherLine>();
            if (stockValue > 0) lines.Add(new PurchaseVoucherLine(s.InventoryAccount, stockValue, "Goods into stock"));
            if (nonStockValue > 0) lines.Add(new PurchaseVoucherLine(s.NonStockAccount, nonStockValue, "Not stocked"));
            return lines;
        }

        /// <summary>
        /// After a direct purchase is reversed (its voucher never sent, or reversed in Accounting) the ledger holds nothing for it,
        /// but stock may have left at another value than it came in at. That difference goes to the variance account.
        /// </summary>
        public static List<SystemVoucherLine> DirectPurchaseReversalDifference(PostingSettings s, decimal receivedStockValue, decimal removedStockValue) =>
            Lines((s.InventoryAccount, receivedStockValue - removedStockValue), (s.PriceVarianceAccount, removedStockValue - receivedStockValue));

        /// <summary>
        /// A purchase voucher's lines must be positive. Billed above the received value: the excess is a variance line.
        /// Billed below: only the billed amount is cleared here, and <see cref="InvoiceShortfall"/> clears the rest.
        /// </summary>
        public static List<PurchaseVoucherLine> Invoice(PostingSettings s, decimal billed, decimal receivedValue)
        {
            var lines = new List<PurchaseVoucherLine> { new(s.GrniAccount, Math.Min(billed, receivedValue), "Goods received") };
            if (billed > receivedValue) lines.Add(new PurchaseVoucherLine(s.PriceVarianceAccount, billed - receivedValue, "Price difference"));
            return lines;
        }

        /// <summary>The journal for a bill below the received value; empty otherwise.</summary>
        public static List<SystemVoucherLine> InvoiceShortfall(PostingSettings s, decimal billed, decimal receivedValue) =>
            billed < receivedValue
                ? Lines((s.GrniAccount, receivedValue - billed), (s.PriceVarianceAccount, billed - receivedValue))
                : new List<SystemVoucherLine>();
    }
}
