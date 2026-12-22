using Erp.Core.Contracts.Accounting;

namespace Erp.Modules.Construction.Tests
{
    /// <summary>Accounting as Construction sees it: posting and cash accounts, and idempotent draft journals by source key.</summary>
    public class FakeAccounting : IPurchaseAccountingGateway
    {
        public readonly List<SystemVoucherRequest> Journals = new();
        private readonly Dictionary<string, string> _status = new();
        public string? Refuse { get; set; }
        public void SetStatus(string key, string status) => _status[key] = status;

        public Task<IReadOnlyList<PostingAccountDto>> ListPostingAccountsAsync() => Task.FromResult<IReadOnlyList<PostingAccountDto>>(new[]
        {
            new PostingAccountDto("5-1-2", "Labour Wages"), new PostingAccountDto("5-1-3", "Labour Tips"),
            new PostingAccountDto("5-1-6", "Site food"), new PostingAccountDto("5-1-9", "Misc"),
            new PostingAccountDto("5-1-4", "Contractor Charges"), new PostingAccountDto("2-1-9", "Contractor Payable"),
            new PostingAccountDto("5-1-5", "Site Staff Salary"), new PostingAccountDto("1-1-9", "Staff Advances")
        });
        public Task<IReadOnlyList<PostingAccountDto>> ListCashAccountsAsync() =>
            Task.FromResult<IReadOnlyList<PostingAccountDto>>(new[] { new PostingAccountDto("CASH", "Site cash") });
        public Task<IReadOnlyList<PurchaseTaxCodeDto>> ListPurchaseTaxCodesAsync() => Task.FromResult<IReadOnlyList<PurchaseTaxCodeDto>>(Array.Empty<PurchaseTaxCodeDto>());

        public Task<SystemVoucherResult> CreateDraftJournalAsync(SystemVoucherRequest request)
        {
            if (Refuse is not null) throw new AccountingRejectedException(Refuse);
            var existing = Journals.FindIndex(j => j.SourceKey == request.SourceKey);
            if (existing >= 0) return Task.FromResult(new SystemVoucherResult(existing + 1, true, _status[request.SourceKey], null));
            Journals.Add(request);
            _status[request.SourceKey] = "Draft";
            return Task.FromResult(new SystemVoucherResult(Journals.Count, false, "Draft", null));
        }

        public Task<SystemVoucherResult> CreateDraftPurchaseAsync(PurchaseVoucherRequest request) => throw new NotSupportedException();
        public Task<SystemVoucherResult> CreateDraftSupplierPaymentAsync(SupplierPaymentVoucherRequest request) => throw new NotSupportedException();
        public Task<decimal> SettleAsync(SupplierSettleRequest request) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<string, OpenAmountDto>> OpenAmountsAsync(string sourceModule, IReadOnlyCollection<string> sourceKeys) =>
            Task.FromResult<IReadOnlyDictionary<string, OpenAmountDto>>(new Dictionary<string, OpenAmountDto>());

        public Task<IReadOnlyDictionary<string, SystemVoucherResult>> FindAsync(string sourceModule, IReadOnlyCollection<string> sourceKeys) =>
            Task.FromResult<IReadOnlyDictionary<string, SystemVoucherResult>>(sourceKeys.Where(_status.ContainsKey)
                .ToDictionary(k => k, k => new SystemVoucherResult(Journals.FindIndex(j => j.SourceKey == k) + 1, true, _status[k], null)));
    }
}
