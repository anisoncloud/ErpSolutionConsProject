namespace Erp.Modules.PurchaseInventory.Enums
{
    public enum PriceKind { Purchase = 1, Sale = 2 }

    /// <summary>Prospect = in the directory only; Supplier = we have bought from it (an approved order), so Accounting knows it.</summary>
    public enum SupplierStage { Prospect = 1, Supplier = 2 }

    public enum RfqStatus { Draft = 1, Sent = 2, Closed = 3, Awarded = 4, Cancelled = 5 }

    public enum QuotationStatus { Received = 1, Awarded = 2, Rejected = 3 }

    /// <summary>Ordered = every line is fully on purchase orders.</summary>
    public enum RequisitionStatus { Draft = 1, Submitted = 2, Approved = 3, Ordered = 4, Cancelled = 5 }

    public enum PurchaseOrderStatus { Draft = 1, Submitted = 2, Approved = 3, Sent = 4, PartiallyReceived = 5, Received = 6, Closed = 7, Cancelled = 8 }

    /// <summary>Draft = delivered quantities recorded; Inspected = accepted and rejected decided; Posted = in stock and on the order.</summary>
    public enum GoodsReceiptStatus { Draft = 1, Inspected = 2, Posted = 3, Cancelled = 4, Reversed = 5 }

    public enum StockMovementType { Receipt = 1, ReceiptReversal = 2, Issue = 3, IssueReversal = 4, AdjustmentIn = 5, AdjustmentOut = 6 }

    public enum StockIssueStatus { Draft = 1, Posted = 2, Cancelled = 3, Reversed = 4 }

    /// <summary>Approved invoices can be sent to Accounting.</summary>
    public enum SupplierInvoiceStatus { Draft = 1, Approved = 2, Cancelled = 3 }

    /// <summary>Approving a submitted adjustment posts it.</summary>
    public enum StockAdjustmentStatus { Draft = 1, Submitted = 2, Posted = 3, Cancelled = 4 }
}
