using Erp.Core.Contracts.Accounting;
using Erp.Modules.PurchaseInventory.Entities;

namespace Erp.Modules.PurchaseInventory.Services
{
    /// <summary>
    /// Which accounts each stock event and invoice debits and credits. Pure, so it can be tested.
    /// Receipt: Dr inventory (stocked) and non-stock, Cr received-not-invoiced. Issue: Dr consumption, Cr inventory.
    /// Adjustment: inventory against the adjustment account. Invoice: Dr received-not-invoiced (and variance), Cr supplier.
    /// A cost center (a construction project's code) goes on the cost lines only: consumption and non-stock, never on
    /// inventory, received-not-invoiced or cash.
    /// </summary>
    public static class PostingBuilder
    {
        /// <summary>Collects signed amounts per account (positive = debit) and turns them into balanced journal lines.</summary>
        private static List<SystemVoucherLine> Lines(params (string Account, decimal Amount)[] entries) =>
            CostLines(entries.Select(e => (e.Account, e.Amount, (string?)null)).ToArray());

        /// <summary>As <see cref="Lines"/>, kept apart per cost center.</summary>
        private static List<SystemVoucherLine> CostLines(params (string Account, decimal Amount, string? CostCenter)[] entries) =>
            entries.GroupBy(e => (Account: e.Account.ToUpperInvariant(), e.CostCenter))
                .Select(g => (Account: g.First().Account, g.Key.CostCenter, Amount: g.Sum(e => e.Amount)))
                .Where(e => e.Amount != 0)
                .Select(e => new SystemVoucherLine(e.Account, Math.Max(e.Amount, 0), Math.Max(-e.Amount, 0), null, string.IsNullOrWhiteSpace(e.CostCenter) ? null : e.CostCenter))
                .ToList();

        /// <param name="creditAccount">What the receipt clears: received-not-invoiced (the default), or goods paid for, not received
        /// for an order billed in full before delivery.</param>
        public static List<SystemVoucherLine> Receipt(PostingSettings s, decimal stockValue, decimal nonStockValue, string? costCenter = null, string? creditAccount = null) =>
            CostLines((s.InventoryAccount, stockValue, null), (s.NonStockAccount, nonStockValue, costCenter), (creditAccount ?? s.GrniAccount, -(stockValue + nonStockValue), null));

        /// <summary>
        /// Undoes a receipt. Stock may leave at another value than it came in at (see StockBalance.TakeBack); that difference
        /// goes to the variance account so that received-not-invoiced (or goods paid for, not received) is cleared exactly.
        /// </summary>
        public static List<SystemVoucherLine> ReceiptReversal(PostingSettings s, decimal receivedStockValue, decimal removedStockValue, decimal nonStockValue,
            string? costCenter = null, string? creditAccount = null) =>
            CostLines((creditAccount ?? s.GrniAccount, receivedStockValue + nonStockValue, null), (s.InventoryAccount, -removedStockValue, null),
                (s.NonStockAccount, -nonStockValue, costCenter), (s.PriceVarianceAccount, removedStockValue - receivedStockValue, null));

        /// <summary>A bill for a whole order before delivery: Dr goods paid for, not received; Accounting credits the supplier.</summary>
        public static List<PurchaseVoucherLine> UpfrontBill(PostingSettings s, decimal orderTotal) =>
            new() { new PurchaseVoucherLine(s.ReceiptCreditAccount(billedUpfront: true), orderTotal, "Goods paid for, to be delivered") };

        /// <param name="value">Positive for an issue, negative for its reversal.</param>
        public static List<SystemVoucherLine> Issue(PostingSettings s, decimal value, string? costCenter = null) =>
            CostLines((s.ConsumptionAccount, value, costCenter), (s.InventoryAccount, -value, null));

        public static List<SystemVoucherLine> Adjustment(PostingSettings s, decimal added, decimal removed) =>
            Lines((s.InventoryAccount, added), (s.AdjustmentAccount, -added), (s.AdjustmentAccount, removed), (s.InventoryAccount, -removed));

        /// <summary>A direct purchase paid at once: Dr inventory (stocked) and non-stock, Cr the cash or bank account.</summary>
        public static List<SystemVoucherLine> DirectPurchaseCash(PostingSettings s, decimal stockValue, decimal nonStockValue, string cashAccount,
            string? costCenter = null) =>
            CostLines((s.InventoryAccount, stockValue, null), (s.NonStockAccount, nonStockValue, costCenter), (cashAccount, -(stockValue + nonStockValue), null));

        /// <summary>A direct purchase on credit: the debit lines of a purchase voucher; Accounting credits the supplier.</summary>
        public static List<PurchaseVoucherLine> DirectPurchaseCredit(PostingSettings s, decimal stockValue, decimal nonStockValue, string? costCenter = null)
        {
            var lines = new List<PurchaseVoucherLine>();
            if (stockValue > 0) lines.Add(new PurchaseVoucherLine(s.InventoryAccount, stockValue, "Goods into stock"));
            if (nonStockValue > 0) lines.Add(new PurchaseVoucherLine(s.NonStockAccount, nonStockValue, "Not stocked", costCenter));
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
