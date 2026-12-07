namespace Erp.Core.Contracts.Accounting
{
    /// <summary>An output VAT code usable on a sale. Only codes mapped to a ledger account are offered.</summary>
    public record SalesTaxCodeDto(int Id, string Code, string Name, decimal RatePercent);

    /// <summary>
    /// What Sales needs from Accounting. Like <see cref="IPurchaseAccountingGateway"/>, anything it will create later is a draft voucher
    /// that still goes through Accounting's approval and posting. Reuses <see cref="PostingAccountDto"/> for the accounts it may post to.
    /// </summary>
    public interface ISalesAccountingGateway
    {
        /// <summary>Active, postable accounts that are not control, cash or bank accounts.</summary>
        Task<IReadOnlyList<PostingAccountDto>> ListPostingAccountsAsync();
        /// <summary>Active output VAT codes, effective today, with a ledger account.</summary>
        Task<IReadOnlyList<SalesTaxCodeDto>> ListSalesTaxCodesAsync();
    }
}
