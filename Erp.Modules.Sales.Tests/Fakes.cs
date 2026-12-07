using Erp.Core.Contracts.Accounting;

namespace Erp.Modules.Sales.Tests
{
    /// <summary>Accounting's output VAT codes: VAT15 under the given id, and VAT5 under that id + 1.</summary>
    internal class FakeTaxCodes : ISalesAccountingGateway
    {
        private readonly int _vat15;
        public FakeTaxCodes(int vat15) => _vat15 = vat15;

        public Task<IReadOnlyList<PostingAccountDto>> ListPostingAccountsAsync() =>
            Task.FromResult<IReadOnlyList<PostingAccountDto>>(Array.Empty<PostingAccountDto>());

        public Task<IReadOnlyList<SalesTaxCodeDto>> ListSalesTaxCodesAsync() =>
            Task.FromResult<IReadOnlyList<SalesTaxCodeDto>>(new[]
            {
                new SalesTaxCodeDto(_vat15, "VAT15", "VAT 15%", 15), new SalesTaxCodeDto(_vat15 + 1, "VAT5", "VAT 5%", 5)
            });
    }

    /// <summary>Accounting's customer parties: hands out 100 + the directory customer's id.</summary>
    internal class FakeParties : ISalesCustomerPartyService
    {
        public Task<int> EnsureAsync(SalesCustomerPartyRequest request, CancellationToken ct = default) => Task.FromResult(100 + request.SourceCustomerId);
        public Task LinkAsync(int partyId, int sourceCustomerId, CancellationToken ct = default) => Task.CompletedTask;
        public Task UpdateContactAsync(int partyId, SalesCustomerPartyRequest request, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<CustomerPartyDto>> ListCustomersAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CustomerPartyDto>>(Array.Empty<CustomerPartyDto>());
    }

    /// <summary>Accounting's drafts: keeps what was sent (journals and invoices) and answers "already exists" by key.</summary>
    internal class FakeAccounting : ISalesPostingGateway
    {
        public List<SystemVoucherRequest> Sent { get; } = new();
        public List<SalesInvoiceVoucherRequest> Invoices { get; } = new();
        private readonly List<string> _keys = new();

        private SystemVoucherResult? Existing(string module, string key)
        {
            var i = _keys.IndexOf(module + "|" + key);
            return i < 0 ? null : new SystemVoucherResult(i + 1, true, "Draft", null);
        }

        private SystemVoucherResult Add(string module, string key)
        {
            _keys.Add(module + "|" + key);
            return new SystemVoucherResult(_keys.Count, false, "Draft", null);
        }

        public Task<SystemVoucherResult> CreateDraftJournalAsync(SystemVoucherRequest request)
        {
            if (Existing(request.SourceModule, request.SourceKey) is { } found) return Task.FromResult(found);
            if (request.Lines.Sum(l => l.Debit) != request.Lines.Sum(l => l.Credit)) throw new AccountingRejectedException("Not balanced.");
            Sent.Add(request);
            return Task.FromResult(Add(request.SourceModule, request.SourceKey));
        }

        public Task<SystemVoucherResult> CreateDraftSalesInvoiceAsync(SalesInvoiceVoucherRequest request)
        {
            if (Existing(request.SourceModule, request.SourceKey) is { } found) return Task.FromResult(found);
            // What Accounting checks: each code's base is the net of its lines.
            foreach (var v in request.Vat)
                if (request.Lines.Where(l => l.VatCodeId == v.VatCodeId).Sum(l => l.NetAmount) != v.Base) throw new AccountingRejectedException("Base mismatch.");
            Invoices.Add(request);
            return Task.FromResult(Add(request.SourceModule, request.SourceKey));
        }

        public Task<IReadOnlyDictionary<string, SystemVoucherResult>> FindAsync(string sourceModule, IReadOnlyCollection<string> sourceKeys) =>
            Task.FromResult<IReadOnlyDictionary<string, SystemVoucherResult>>(sourceKeys.Distinct()
                .Select(k => (k, r: Existing(sourceModule, k))).Where(x => x.r != null).ToDictionary(x => x.k, x => x.r!));
    }
}
