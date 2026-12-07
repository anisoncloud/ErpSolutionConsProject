namespace Erp.Core.Contracts.Accounting
{
    /// <summary>An output VAT code usable on a sale. Only codes mapped to a ledger account are offered.</summary>
    public record SalesTaxCodeDto(int Id, string Code, string Name, decimal RatePercent);

    /// <summary>An income line of a sales invoice: net amount before VAT, and the VAT code its VAT was charged under.</summary>
    public record SalesInvoiceVoucherLine(string AccountCode, decimal NetAmount, int VatCodeId, string? Narration = null);

    /// <summary>The VAT charged under one code: base = net of that code's lines; the rate actually used (custom VAT may differ from the code's).</summary>
    public record SalesInvoiceVat(int VatCodeId, decimal Base, decimal Amount, decimal RatePercent);

    /// <summary>
    /// A sales invoice proposed to Accounting, idempotent by <see cref="SourceModule"/> + <see cref="SourceKey"/>.
    /// <see cref="CustomerPartyId"/> is the Accounting customer party.
    /// </summary>
    public record SalesInvoiceVoucherRequest(string SourceModule, string SourceKey, int CustomerPartyId, DateTime Date, DateTime DueDate,
        string? Reference, string? Narration, IReadOnlyList<SalesInvoiceVoucherLine> Lines, IReadOnlyList<SalesInvoiceVat> Vat);

    /// <summary>
    /// Money received from a customer, proposed as a draft <b>receipt</b>: Dr the cash/bank account, Cr the customer's receivable. It is
    /// sent unmatched (an advance in Accounting); its matches to invoices follow as <see cref="SalesMatchRequest"/>s.
    /// </summary>
    public record SalesReceiptVoucherRequest(string SourceModule, string SourceKey, int CustomerPartyId, DateTime Date, string CashAccountCode,
        decimal Amount, string? Reference, string? Narration);

    /// <summary>
    /// Part of a credit (a receipt or a credit note) matched to an invoice, both already sent and <b>posted</b> in Accounting (found by their source keys). Applied at once
    /// on the customer's open items; idempotent by <see cref="SourceModule"/> + <see cref="SourceKey"/>.
    /// </summary>
    public record SalesMatchRequest(string SourceModule, string SourceKey, string CreditSourceKey, string InvoiceSourceKey, decimal Amount, DateTime Date);

    /// <summary>
    /// Sending Sales' entries to Accounting as <b>draft</b> vouchers, idempotent by source module + key, and reading their state live
    /// (as <see cref="IPurchaseAccountingGateway"/> does). Refusals come as <see cref="AccountingRejectedException"/>.
    /// </summary>
    public interface ISalesPostingGateway
    {
        Task<SystemVoucherResult> CreateDraftJournalAsync(SystemVoucherRequest request);
        /// <summary>
        /// A customer invoice as a draft <b>sales voucher</b>: Dr the customer's receivable, Cr income (net, per line) and Cr output VAT
        /// <b>as Sales charged it</b> (per code). Accounting checks the party, accounts and codes but does not recalculate the VAT.
        /// </summary>
        Task<SystemVoucherResult> CreateDraftSalesInvoiceAsync(SalesInvoiceVoucherRequest request);
        /// <summary>
        /// A credit note as a draft <b>sales credit note voucher</b>, the reverse of an invoice: Dr income and output VAT <b>as Sales credited
        /// them</b> (per code, at the invoice's rates), Cr the customer's receivable. Same request as an invoice (the due date is the note date).
        /// </summary>
        Task<SystemVoucherResult> CreateDraftSalesCreditNoteAsync(SalesInvoiceVoucherRequest request);
        /// <summary>The vouchers that exist (not deleted) for these source keys, by key.</summary>
        Task<IReadOnlyDictionary<string, SystemVoucherResult>> FindAsync(string sourceModule, IReadOnlyCollection<string> sourceKeys);
        /// <summary>A customer receipt as a draft receipt voucher, unmatched. Accounting will not let it be edited (delete and send again).</summary>
        Task<SystemVoucherResult> CreateDraftCustomerReceiptAsync(SalesReceiptVoucherRequest request);
        /// <summary>Matches a posted receipt or credit note to a posted invoice of the same customer. Needs Accounting's posting permission.</summary>
        Task MatchAsync(SalesMatchRequest request);
        /// <summary>Which of these match keys Accounting has applied.</summary>
        Task<IReadOnlySet<string>> FindMatchesAsync(string sourceModule, IReadOnlyCollection<string> sourceKeys);
        /// <summary>Active cash and bank accounts a receipt can go to.</summary>
        Task<IReadOnlyList<PostingAccountDto>> ListCashAccountsAsync();
    }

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

    /// <summary>
    /// A customer from the Sales directory that Accounting should know as a customer party. <see cref="SourceCustomerId"/> is the
    /// directory id and makes the request idempotent. <see cref="CrmCompanyId"/>, when set, lets Accounting reuse the party CRM already
    /// created for that company instead of making a second one.
    /// </summary>
    public record SalesCustomerPartyRequest(int SourceCustomerId, int? CrmCompanyId, string Code, string Name, string? ContactPerson,
        string? Phone, string? Email, string? Address, string? Tin, string? Bin, decimal CreditLimit, int PaymentTermsDays, bool IsActive = true);

    /// <summary>An Accounting customer party as Sales sees it. <see cref="Id"/> is the party id.</summary>
    public record CustomerPartyDto(int Id, string Code, string Name, string? ContactPerson, string? Phone, string? Email, string? Address,
        string? Tin, string? Bin, decimal CreditLimit, int PaymentTermsDays, bool IsActive, int? CrmCompanyId, int? SalesCustomerId);

    /// <summary>
    /// Creates and links Accounting customer parties for Sales directory customers. Implemented by Accounting. It does not open a
    /// transaction of its own, so callers can include it in theirs. Refusals are <see cref="AccountingRejectedException"/>.
    /// </summary>
    public interface ISalesCustomerPartyService
    {
        /// <summary>
        /// The party linked to this directory customer; else the unlinked party of its CRM company, now linked; else a new party on
        /// the receivable control account.
        /// </summary>
        Task<int> EnsureAsync(SalesCustomerPartyRequest request, CancellationToken ct = default);
        /// <summary>Links an existing customer party to a directory customer (import, or a CRM company that already has a party).</summary>
        Task LinkAsync(int partyId, int sourceCustomerId, CancellationToken ct = default);
        /// <summary>Copies the name and contact fields to the linked party. Never credit limit, terms, TIN/BIN or the control account.</summary>
        Task UpdateContactAsync(int partyId, SalesCustomerPartyRequest request, CancellationToken ct = default);
        /// <summary>Every customer party, active or not.</summary>
        Task<IReadOnlyList<CustomerPartyDto>> ListCustomersAsync(CancellationToken ct = default);
    }
}
