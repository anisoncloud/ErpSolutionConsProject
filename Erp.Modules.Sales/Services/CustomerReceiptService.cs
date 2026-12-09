using Erp.Core.Contracts.Accounting;
using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Repositories;
using Erp.Modules.Sales.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Sales.Services
{
    /// <summary>
    /// Customer receipts (RCV-): money in to one of Accounting's cash or bank accounts, matched to the customer's posted invoices; what is not
    /// matched is the customer's advance and can be matched later. Posting applies the matches and makes the buyer an Accounting customer, in
    /// one transaction. The receipt and each match reach Accounting from Send to Accounting.
    /// </summary>
    public interface ICustomerReceiptService
    {
        bool Available { get; }
        Task<List<ReceiptListItemDto>> ListAsync(string? term, CustomerReceiptStatus? status);
        Task<ReceiptDto?> GetAsync(int id);
        Task<List<InvoicePaymentDto>> ListForInvoiceAsync(int invoiceId);
        Task<List<CustomerOptionDto>> ListCustomersAsync();
        Task<IReadOnlyList<PostingAccountDto>> ListCashAccountsAsync();
        /// <summary>A new receipt, with the customer's unpaid invoices when a customer is given.</summary>
        Task<ReceiptEditDto> NewAsync(int? customerId);
        Task<ReceiptEditDto?> GetForEditAsync(int id);
        /// <summary>Fills a form's display fields and its unpaid invoices again (after a refused save or a customer change).</summary>
        Task FillAsync(ReceiptEditDto dto);
        Task<int> SaveAsync(ReceiptEditDto dto);
        Task PostAsync(int id);
        Task CancelAsync(int id, string reason);
        Task<ReceiptMatchFormDto> NewMatchAsync(int id);
        Task MatchAsync(int id, IEnumerable<ReceiptMatchDto> matches);
    }

    public class CustomerReceiptService : ICustomerReceiptService
    {
        private readonly ISalesUnitOfWork _uow;
        private readonly ISalesUserContext _user;
        private readonly ISalesPostingGateway? _accounting;
        private readonly ISalesCustomerPartyService? _parties;

        public CustomerReceiptService(ISalesUnitOfWork uow, ISalesUserContext user, ISalesPostingGateway? accounting = null,
            ISalesCustomerPartyService? parties = null)
        {
            _uow = uow;
            _user = user;
            _accounting = accounting;
            _parties = parties;
        }

        public bool Available => _accounting is not null;

        private void Require(string permission)
        {
            if (!_user.HasPermission(permission)) throw new SalesDomainException("You do not have permission to do this.");
        }

        private async Task<CustomerReceipt> LoadAsync(int id) =>
            await _uow.CustomerReceipts.Query().Include(r => r.Allocations).FirstOrDefaultAsync(r => r.Id == id && !r.IsDeleted)
            ?? throw new SalesDomainException("The receipt was not found.");

        private static string StatusText(CustomerReceiptStatus s) => s.ToString();

        public async Task<IReadOnlyList<PostingAccountDto>> ListCashAccountsAsync() =>
            _accounting is null ? Array.Empty<PostingAccountDto>() : await _accounting.ListCashAccountsAsync();

        public async Task<List<CustomerOptionDto>> ListCustomersAsync() =>
            await _uow.Customers.Query().AsNoTracking().Where(c => !c.IsDeleted && c.IsActive && !c.IsWalkIn).OrderBy(c => c.Name)
                .Select(c => new CustomerOptionDto(c.Id, c.Code, c.Name, c.AccountingPartyId == null, c.PaymentTermsDays)).ToListAsync();

        public async Task<List<ReceiptListItemDto>> ListAsync(string? term, CustomerReceiptStatus? status)
        {
            var q = _uow.CustomerReceipts.Query().AsNoTracking().Include(r => r.Allocations).Where(r => !r.IsDeleted);
            if (status is CustomerReceiptStatus st) q = q.Where(r => r.Status == st);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                var customers = _uow.Customers.Query().Where(c => c.Name.Contains(t) || c.Code.Contains(t)).Select(c => c.Id);
                q = q.Where(r => r.Number.Contains(t) || (r.Reference != null && r.Reference.Contains(t)) || customers.Contains(r.CustomerId));
            }
            var rows = await q.OrderByDescending(r => r.Id).Take(500).ToListAsync();
            var names = await DocumentViews.CustomerNamesAsync(_uow, rows.Select(r => r.CustomerId));
            return rows.Select(r => new ReceiptListItemDto
            {
                Id = r.Id, Number = r.Number, ReceiptDate = r.ReceiptDate, CustomerName = names.GetValueOrDefault(r.CustomerId)?.Name ?? "",
                Method = ReceiptText.Of(r.Method), Amount = r.Amount, Unallocated = r.Unallocated, Status = StatusText(r.Status)
            }).ToList();
        }

        public async Task<ReceiptDto?> GetAsync(int id)
        {
            var r = await _uow.CustomerReceipts.Query().AsNoTracking().Include(x => x.Allocations).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (r is null) return null;
            var customer = (await DocumentViews.CustomerNamesAsync(_uow, new[] { r.CustomerId })).GetValueOrDefault(r.CustomerId);
            var ids = r.Allocations.Select(a => a.SalesInvoiceId).ToList();
            var numbers = await _uow.SalesInvoices.Query().AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Number);
            return new ReceiptDto
            {
                Id = r.Id, Number = r.Number, Status = StatusText(r.Status), CustomerId = r.CustomerId, CustomerName = customer?.Name ?? "",
                CustomerIsProspect = customer?.IsProspect ?? false, ReceiptDate = r.ReceiptDate, Method = ReceiptText.Of(r.Method), Reference = r.Reference,
                CashAccount = $"{r.CashAccountCode} - {r.CashAccountName}", Amount = r.Amount, Matched = r.Allocated, Unallocated = r.Unallocated,
                Notes = r.Notes, CreatedBy = r.CreatedBy, PostedBy = r.PostedBy, PostedAt = r.PostedAt, CancelReason = r.CancelReason,
                CustomerHasUnpaid = (await UnpaidInvoicesAsync(r.CustomerId)).Count > 0,
                Allocations = r.Allocations.OrderBy(a => a.Id)
                    .Select(a => new ReceiptAllocationDto(a.SalesInvoiceId, numbers.GetValueOrDefault(a.SalesInvoiceId, "?"), a.Amount, a.IsApplied, a.AppliedOn)).ToList()
            };
        }

        public async Task<List<InvoicePaymentDto>> ListForInvoiceAsync(int invoiceId)
        {
            var receipts = await _uow.CustomerReceipts.Query().AsNoTracking().Include(r => r.Allocations)
                .Where(r => !r.IsDeleted && r.Allocations.Any(a => a.SalesInvoiceId == invoiceId && a.IsApplied)).ToListAsync();
            return receipts.SelectMany(r => r.Allocations.Where(a => a.SalesInvoiceId == invoiceId && a.IsApplied)
                    .Select(a => new InvoicePaymentDto(r.Id, r.Number, a.Amount, a.AppliedOn)))
                .OrderBy(p => p.AppliedOn).ThenBy(p => p.ReceiptNumber).ToList();
        }

        /// <summary>The customer's posted invoices with something unpaid, oldest due first.</summary>
        private async Task<List<SalesInvoice>> UnpaidInvoicesAsync(int customerId) =>
            (await _uow.SalesInvoices.Query().AsNoTracking()
                .Where(i => i.CustomerId == customerId && !i.IsDeleted && i.Status == SalesInvoiceStatus.Posted && i.PaidAmount < i.Total)
                .ToListAsync())
            .OrderBy(i => i.DueDate).ThenBy(i => i.Id).ToList();

        /// <summary>The unpaid invoices, keeping the amounts already entered (and the invoices they are for, even if paid since).</summary>
        private async Task<List<ReceiptMatchDto>> MatchRowsAsync(int customerId, IReadOnlyList<ReceiptMatchDto> entered)
        {
            var unpaid = customerId > 0 ? await UnpaidInvoicesAsync(customerId) : new List<SalesInvoice>();
            var extra = entered.Where(m => m.Amount != 0 && unpaid.All(i => i.Id != m.InvoiceId)).Select(m => m.InvoiceId).ToList();
            if (extra.Count > 0)
                unpaid.AddRange(await _uow.SalesInvoices.Query().AsNoTracking().Where(i => extra.Contains(i.Id)).ToListAsync());
            return unpaid.Select(i => new ReceiptMatchDto
            {
                InvoiceId = i.Id, InvoiceNumber = i.Number, InvoiceDate = i.DocumentDate, DueDate = i.DueDate, Total = i.Total, Unpaid = i.Unpaid,
                Amount = entered.FirstOrDefault(m => m.InvoiceId == i.Id)?.Amount ?? 0
            }).ToList();
        }

        public async Task<ReceiptEditDto> NewAsync(int? customerId)
        {
            var dto = new ReceiptEditDto { CustomerId = customerId ?? 0 };
            var accounts = await ListCashAccountsAsync();
            if (accounts.Count == 1) dto.CashAccountCode = accounts[0].Code;
            await FillAsync(dto);
            return dto;
        }

        public async Task<ReceiptEditDto?> GetForEditAsync(int id)
        {
            var r = await _uow.CustomerReceipts.Query().AsNoTracking().Include(x => x.Allocations).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (r is null) return null;
            var dto = new ReceiptEditDto
            {
                Id = r.Id, CustomerId = r.CustomerId, ReceiptDate = r.ReceiptDate, Method = r.Method, Reference = r.Reference,
                CashAccountCode = r.CashAccountCode, Amount = r.Amount, Notes = r.Notes,
                Matches = r.Allocations.Select(a => new ReceiptMatchDto { InvoiceId = a.SalesInvoiceId, Amount = a.Amount }).ToList()
            };
            await FillAsync(dto);
            return dto;
        }

        public async Task FillAsync(ReceiptEditDto dto)
        {
            dto.CustomerName = dto.CustomerId > 0
                ? (await DocumentViews.CustomerNamesAsync(_uow, new[] { dto.CustomerId })).GetValueOrDefault(dto.CustomerId)?.Name
                : null;
            dto.Matches = await MatchRowsAsync(dto.CustomerId, dto.Matches);
        }

        /// <summary>Each matched invoice must be this customer's, posted, with at least that much unpaid.</summary>
        private async Task<Dictionary<int, SalesInvoice>> CheckMatchesAsync(int customerId, IReadOnlyList<(int InvoiceId, decimal Amount)> matches, bool tracked)
        {
            var ids = matches.Select(m => m.InvoiceId).ToList();
            var q = _uow.SalesInvoices.Query().Where(i => ids.Contains(i.Id) && !i.IsDeleted);
            var invoices = await (tracked ? q : q.AsNoTracking()).ToDictionaryAsync(i => i.Id);
            foreach (var (invoiceId, amount) in matches)
            {
                if (!invoices.TryGetValue(invoiceId, out var i)) throw new SalesDomainException("A matched invoice was not found.");
                if (i.CustomerId != customerId) throw new SalesDomainException($"{i.Number} belongs to another customer.");
                if (i.Status != SalesInvoiceStatus.Posted) throw new SalesDomainException($"{i.Number} is not posted, so it cannot be paid.");
                if (amount > i.Unpaid) throw new SalesDomainException($"{i.Number}: only {i.Unpaid:N2} is unpaid.");
            }
            return invoices;
        }

        private static List<(int InvoiceId, decimal Amount)> Matches(IEnumerable<ReceiptMatchDto> rows) =>
            rows.Where(m => m.Amount != 0).Select(m => (m.InvoiceId, m.Amount)).ToList();

        public async Task<int> SaveAsync(ReceiptEditDto dto)
        {
            Require(SalesPermissions.ReceiptManage);
            var by = _user.UserName;
            var account = (await ListCashAccountsAsync()).FirstOrDefault(a => string.Equals(a.Code, dto.CashAccountCode, StringComparison.OrdinalIgnoreCase))
                          ?? throw new SalesDomainException("Choose the cash or bank account the money went to.");
            var customer = await _uow.Customers.Query().AsNoTracking().FirstOrDefaultAsync(c => c.Id == dto.CustomerId && !c.IsDeleted)
                           ?? throw new SalesDomainException("Choose a customer.");
            if (customer.IsWalkIn) throw new SalesDomainException("A receipt needs a named customer.");
            var matches = Matches(dto.Matches);
            await CheckMatchesAsync(customer.Id, matches, tracked: false);
            return await InTransactionAsync(async () =>
            {
                CustomerReceipt r;
                if (dto.Id == 0)
                {
                    r = CustomerReceipt.Create(await DocumentNumbers.NextAsync(_uow, "RCV", "RCV", DateTime.Today, by), customer.Id, by);
                    await _uow.CustomerReceipts.AddAsync(r);
                }
                else r = await LoadAsync(dto.Id);
                if (r.CustomerId != customer.Id) r.SetAllocations(Array.Empty<(int, decimal)>(), by);
                r.SetDetails(customer.Id, dto.ReceiptDate, dto.Method, dto.Reference, account.Code, account.Name, dto.Amount, dto.Notes, DateTime.Today, by);
                r.SetAllocations(matches, by);
                await _uow.SaveChangesAsync();
                return r.Id;
            });
        }

        public async Task PostAsync(int id)
        {
            Require(SalesPermissions.ReceiptManage);
            var by = _user.UserName;
            await InTransactionAsync(async () =>
            {
                var r = await LoadAsync(id);
                var matches = r.Allocations.Select(a => (a.SalesInvoiceId, a.Amount)).ToList();
                var invoices = await CheckMatchesAsync(r.CustomerId, matches, tracked: true);
                foreach (var (invoiceId, amount) in matches) invoices[invoiceId].ApplyPayment(r.CustomerId, amount, by);
                var partyId = await CustomerPromotion.EnsureAsync(_uow, _parties, r.CustomerId, by);
                r.Post(partyId, DateTime.UtcNow, by);
                await _uow.SaveChangesAsync();
                return r.Id;
            });
        }

        public async Task CancelAsync(int id, string reason)
        {
            Require(SalesPermissions.ReceiptManage);
            var r = await LoadAsync(id);
            r.Cancel(reason, _user.UserName);
            await _uow.SaveChangesAsync();
        }

        public async Task<ReceiptMatchFormDto> NewMatchAsync(int id)
        {
            var r = await LoadAsync(id);
            if (r.Status != CustomerReceiptStatus.Posted || r.Unallocated <= 0) throw new SalesDomainException("This receipt has no advance left to match.");
            var rows = await MatchRowsAsync(r.CustomerId, Array.Empty<ReceiptMatchDto>());
            if (rows.Count == 0) throw new SalesDomainException("The customer has no unpaid posted invoices.");
            // Suggest the oldest due first, up to the advance.
            var left = r.Unallocated;
            foreach (var m in rows) { m.Amount = Math.Min(left, m.Unpaid); left -= m.Amount; }
            return new ReceiptMatchFormDto
            {
                ReceiptId = r.Id, ReceiptNumber = r.Number, Unallocated = r.Unallocated, Matches = rows,
                CustomerName = (await DocumentViews.CustomerNamesAsync(_uow, new[] { r.CustomerId })).GetValueOrDefault(r.CustomerId)?.Name
            };
        }

        public async Task MatchAsync(int id, IEnumerable<ReceiptMatchDto> matches)
        {
            Require(SalesPermissions.ReceiptManage);
            var by = _user.UserName;
            var list = Matches(matches);
            await InTransactionAsync(async () =>
            {
                var r = await LoadAsync(id);
                var invoices = await CheckMatchesAsync(r.CustomerId, list, tracked: true);
                r.Match(list, DateTime.Today, by);
                foreach (var (invoiceId, amount) in list) invoices[invoiceId].ApplyPayment(r.CustomerId, amount, by);
                await _uow.SaveChangesAsync();
                return r.Id;
            });
        }

        private async Task<T> InTransactionAsync<T>(Func<Task<T>> work)
        {
            try
            {
                return await _uow.ExecuteInTransactionAsync(work);
            }
            catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException?.Message.Contains("IX_", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new SalesDomainException("Someone else changed this receipt or its invoices at the same moment. Please try again.");
            }
        }
    }
}
