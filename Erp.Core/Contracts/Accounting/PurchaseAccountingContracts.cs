namespace Erp.Core.Contracts.Accounting
{
    /// <summary>An account another module may post to (active, not a group, control, cash or bank account).</summary>
    public record PostingAccountDto(string Code, string Name);

    /// <summary>A tax code usable on a purchase: input VAT, or a withholding deducted from what is paid.</summary>
    public record PurchaseTaxCodeDto(int Id, string Code, string Name, decimal RatePercent, bool IsWithholding);

    /// <summary>A debit line of a purchase voucher. <see cref="CostCenter"/>: e.g. a construction project code.</summary>
    public record PurchaseVoucherLine(string AccountCode, decimal Amount, string? Narration = null, string? CostCenter = null);

    /// <summary>
    /// A supplier's bill proposed to Accounting. Amounts are before tax; Accounting computes VAT and withholding from the codes.
    /// <see cref="SourceModule"/> + <see cref="SourceKey"/> make it idempotent, like <see cref="SystemVoucherRequest"/>.
    /// </summary>
    public record PurchaseVoucherRequest(string SourceModule, string SourceKey, int SupplierId, DateTime Date, DateTime? DueDate,
        string? Reference, string? Narration, IReadOnlyList<PurchaseVoucherLine> Lines, int? VatCodeId, int? WithholdingCodeId);

    /// <summary>
    /// Money paid to a supplier, proposed as a draft <b>payment</b>: Dr the supplier's payable, Cr the cash or bank account. It is sent
    /// unmatched, so until it is matched to bills it is the supplier's advance.
    /// </summary>
    public record SupplierPaymentVoucherRequest(string SourceModule, string SourceKey, int SupplierId, DateTime Date, string CashAccountCode,
        decimal Amount, string? Reference, string? Narration);

    /// <summary>
    /// Matches posted payments to posted bills of one supplier, oldest first, as far as both have money left. Both lists are source
    /// keys, in the order to use them. Safe to repeat: what is already matched is not matched again.
    /// </summary>
    public record SupplierSettleRequest(string SourceModule, int SupplierId, IReadOnlyList<string> PaymentKeys, IReadOnlyList<string> BillKeys, DateTime Date);

    /// <summary>A posted payment's or bill's amount in Accounting and what is not matched yet.</summary>
    public record OpenAmountDto(decimal Amount, decimal Outstanding);

    /// <summary>Accounting refused the entry. The message is safe to show to the user.</summary>
    public class AccountingRejectedException : Exception
    {
        public AccountingRejectedException(string message) : base(message) { }
    }

    /// <summary>
    /// What Purchase and Inventory needs from Accounting. Everything it creates is a <b>draft</b> voucher that still goes through
    /// Accounting's approval and posting. The state of an entry is read live with <see cref="FindAsync"/> rather than from
    /// events, because events are not durable and deleting a draft raises none.
    /// </summary>
    public interface IPurchaseAccountingGateway
    {
        Task<IReadOnlyList<PostingAccountDto>> ListPostingAccountsAsync();
        /// <summary>The active cash and bank accounts, for purchases paid at once.</summary>
        Task<IReadOnlyList<PostingAccountDto>> ListCashAccountsAsync();
        Task<IReadOnlyList<PurchaseTaxCodeDto>> ListPurchaseTaxCodesAsync();
        Task<SystemVoucherResult> CreateDraftJournalAsync(SystemVoucherRequest request);
        Task<SystemVoucherResult> CreateDraftPurchaseAsync(PurchaseVoucherRequest request);
        /// <summary>The vouchers that exist (not deleted) for these source keys, by key.</summary>
        Task<IReadOnlyDictionary<string, SystemVoucherResult>> FindAsync(string sourceModule, IReadOnlyCollection<string> sourceKeys);
        /// <summary>A supplier payment as a draft payment voucher, unmatched (an advance until matched).</summary>
        Task<SystemVoucherResult> CreateDraftSupplierPaymentAsync(SupplierPaymentVoucherRequest request);
        /// <summary>Matches posted payments to posted bills; returns the amount matched now. Needs Accounting's posting permission.</summary>
        Task<decimal> SettleAsync(SupplierSettleRequest request);
        /// <summary>The amount and what is not matched yet, for the posted payments and bills among these source keys.</summary>
        Task<IReadOnlyDictionary<string, OpenAmountDto>> OpenAmountsAsync(string sourceModule, IReadOnlyCollection<string> sourceKeys);
    }
}
