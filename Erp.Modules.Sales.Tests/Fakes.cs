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
        private readonly CustomerPartyDto[] _customers;
        public FakeParties(params CustomerPartyDto[] customers) => _customers = customers;

        public Task<int> EnsureAsync(SalesCustomerPartyRequest request, CancellationToken ct = default) => Task.FromResult(100 + request.SourceCustomerId);
        public Task LinkAsync(int partyId, int sourceCustomerId, CancellationToken ct = default) => Task.CompletedTask;
        public Task UpdateContactAsync(int partyId, SalesCustomerPartyRequest request, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<CustomerPartyDto>> ListCustomersAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CustomerPartyDto>>(_customers);
    }

    /// <summary>
    /// Accounting's drafts: keeps what was sent and answers "already exists" by key. A voucher is a draft until the test calls
    /// <see cref="PostVoucher"/>; matches need both documents posted, as in Accounting.
    /// </summary>
    internal class FakeAccounting : ISalesPostingGateway
    {
        public List<SystemVoucherRequest> Sent { get; } = new();
        public List<SalesInvoiceVoucherRequest> Invoices { get; } = new();
        public List<SalesReceiptVoucherRequest> Receipts { get; } = new();
        public List<SalesMatchRequest> Matches { get; } = new();
        private readonly List<string> _keys = new();
        private readonly HashSet<string> _posted = new();

        /// <summary>Accounting approves and posts the voucher sent under this key.</summary>
        public void PostVoucher(string key) => _posted.Add(key);

        private SystemVoucherResult? Existing(string module, string key)
        {
            var i = _keys.IndexOf(module + "|" + key);
            return i < 0 ? null : new SystemVoucherResult(i + 1, true, _posted.Contains(key) ? "Posted" : "Draft", null);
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

        public List<SalesInvoiceVoucherRequest> CreditNotes { get; } = new();

        public Task<SystemVoucherResult> CreateDraftSalesCreditNoteAsync(SalesInvoiceVoucherRequest request)
        {
            if (Existing(request.SourceModule, request.SourceKey) is { } found) return Task.FromResult(found);
            foreach (var v in request.Vat)
                if (request.Lines.Where(l => l.VatCodeId == v.VatCodeId).Sum(l => l.NetAmount) != v.Base) throw new AccountingRejectedException("Base mismatch.");
            CreditNotes.Add(request);
            return Task.FromResult(Add(request.SourceModule, request.SourceKey));
        }

        public Task<SystemVoucherResult> CreateDraftCustomerReceiptAsync(SalesReceiptVoucherRequest request)
        {
            if (Existing(request.SourceModule, request.SourceKey) is { } found) return Task.FromResult(found);
            Receipts.Add(request);
            return Task.FromResult(Add(request.SourceModule, request.SourceKey));
        }

        public Task MatchAsync(SalesMatchRequest request)
        {
            if (Matches.Any(m => m.SourceKey == request.SourceKey)) return Task.CompletedTask;
            if (!_posted.Contains(request.CreditSourceKey) || !_posted.Contains(request.InvoiceSourceKey))
                throw new AccountingRejectedException("Accounting has not posted both documents yet.");
            Matches.Add(request);
            return Task.CompletedTask;
        }

        public Task<IReadOnlySet<string>> FindMatchesAsync(string sourceModule, IReadOnlyCollection<string> sourceKeys) =>
            Task.FromResult<IReadOnlySet<string>>(Matches.Where(m => m.SourceModule == sourceModule && sourceKeys.Contains(m.SourceKey)).Select(m => m.SourceKey).ToHashSet());

        public Task<IReadOnlyList<PostingAccountDto>> ListCashAccountsAsync() =>
            Task.FromResult<IReadOnlyList<PostingAccountDto>>(new[] { new PostingAccountDto("1110", "Cash in hand"), new PostingAccountDto("1120", "City Bank") });

        public Task<IReadOnlyDictionary<string, SystemVoucherResult>> FindAsync(string sourceModule, IReadOnlyCollection<string> sourceKeys) =>
            Task.FromResult<IReadOnlyDictionary<string, SystemVoucherResult>>(sourceKeys.Distinct()
                .Select(k => (k, r: Existing(sourceModule, k))).Where(x => x.r != null).ToDictionary(x => x.k, x => x.r!));
    }
}
