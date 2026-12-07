using Erp.Core.Contracts.Accounting;
using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Repositories;
using Erp.Modules.Sales.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Sales.Services
{
    /// <summary>
    /// Sales orders (SO-): draft, submitted, approved by someone else. Approving checks the credit limit and makes a prospect an
    /// Accounting customer, in one transaction.
    /// </summary>
    public interface ISalesOrderService
    {
        Task<List<DocumentListItemDto>> ListAsync(string? term, string? status);
        Task<DocumentViewDto?> GetAsync(int id);
        Task<SalesOrderEditDto?> GetForEditAsync(int id);
        Task<int> SaveAsync(SalesOrderEditDto dto);
        Task SubmitAsync(int id);
        Task<ApprovalResult> ApproveAsync(int id);
        Task RejectAsync(int id, string reason);
        Task CancelAsync(int id, string reason);
        Task<List<CustomerOptionDto>> ListCustomersAsync();
    }

    public class SalesOrderService : ISalesOrderService
    {
        private readonly ISalesUnitOfWork _uow;
        private readonly ISalesUserContext _user;
        private readonly DocumentPricer _pricer;
        private readonly ISalesCustomerPartyService? _parties;

        public SalesOrderService(ISalesUnitOfWork uow, ISalesUserContext user, IPricingService pricing, ISalesCustomerPartyService? parties = null)
        {
            _uow = uow;
            _user = user;
            _pricer = new DocumentPricer(uow, user, pricing);
            _parties = parties;
        }

        private void Require(string permission)
        {
            if (!_user.HasPermission(permission)) throw new SalesDomainException("You do not have permission to do this.");
        }

        private async Task<SalesOrder> LoadAsync(int id) =>
            await _uow.SalesOrders.Query().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == id && !o.IsDeleted)
            ?? throw new SalesDomainException("The order was not found.");

        public async Task<List<CustomerOptionDto>> ListCustomersAsync() =>
            await _uow.Customers.Query().AsNoTracking().Where(c => !c.IsDeleted && c.IsActive && !c.IsWalkIn).OrderBy(c => c.Name)
                .Select(c => new CustomerOptionDto(c.Id, c.Code, c.Name, c.AccountingPartyId == null, c.PaymentTermsDays)).ToListAsync();

        public async Task<List<DocumentListItemDto>> ListAsync(string? term, string? status)
        {
            var q = _uow.SalesOrders.Query().AsNoTracking().Where(x => !x.IsDeleted);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                var customers = _uow.Customers.Query().Where(c => c.Name.Contains(t) || c.Code.Contains(t)).Select(c => c.Id);
                q = q.Where(x => x.Number.Contains(t) || (x.CustomerReference != null && x.CustomerReference.Contains(t)) || customers.Contains(x.CustomerId));
            }
            if (Enum.TryParse<SalesOrderStatus>(status, out var s)) q = q.Where(x => x.Status == s);
            var rows = await q.OrderByDescending(x => x.Id).Take(500).ToListAsync();
            var names = await DocumentViews.CustomerNamesAsync(_uow, rows.Select(r => r.CustomerId));
            return rows.Select(x => new DocumentListItemDto
            {
                Id = x.Id, Number = x.Number, DocumentDate = x.DocumentDate, CustomerName = names.GetValueOrDefault(x.CustomerId)?.Name ?? "",
                Status = StatusText.Of(x), Total = x.Total, DueOrValidDate = x.ExpectedDate
            }).ToList();
        }

        public async Task<DocumentViewDto?> GetAsync(int id)
        {
            var o = await _uow.SalesOrders.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (o is null) return null;
            var dto = await DocumentViews.MapAsync(_uow, o, o.Lines, StatusText.Of(o));
            dto.ExpectedDate = o.ExpectedDate; dto.PaymentTermsDays = o.PaymentTermsDays; dto.DeliveryAddress = o.DeliveryAddress;
            dto.CustomerReference = o.CustomerReference; dto.QuotationId = o.QuotationId; dto.ApprovedBy = o.ApprovedBy; dto.ApprovedAt = o.ApprovedAt;
            dto.RejectionReason = o.RejectionReason; dto.CancelReason = o.CancelReason; dto.CloseReason = o.CloseReason;
            if (o.QuotationId is int qid)
                dto.QuotationNumber = await _uow.Quotations.Query().AsNoTracking().Where(q => q.Id == qid).Select(q => q.Number).FirstOrDefaultAsync();
            return dto;
        }

        public async Task<SalesOrderEditDto?> GetForEditAsync(int id)
        {
            var o = await _uow.SalesOrders.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (o is null) return null;
            var dto = new SalesOrderEditDto
            {
                ExpectedDate = o.ExpectedDate, PaymentTermsDays = o.PaymentTermsDays, DeliveryAddress = o.DeliveryAddress, CustomerReference = o.CustomerReference
            };
            DocumentViews.FillEdit(dto, o, o.Lines);
            return dto;
        }

        public async Task<int> SaveAsync(SalesOrderEditDto dto)
        {
            Require(SalesPermissions.OrderManage);
            var by = _user.UserName;
            var today = DateTime.Today;
            var customer = await _pricer.CustomerAsync(dto.CustomerId);
            var terms = dto.PaymentTermsDays ?? customer.PaymentTermsDays;
            try
            {
                return await _uow.ExecuteInTransactionAsync(async () =>
                {
                    SalesOrder o;
                    if (dto.Id == 0)
                    {
                        o = SalesOrder.Create(await DocumentNumbers.NextAsync(_uow, "SO", "SO", today, by), customer.Id, today, dto.ExpectedDate, terms,
                            dto.DeliveryAddress ?? customer.Address, dto.CustomerReference, dto.Notes, by);
                        await _uow.SalesOrders.AddAsync(o);
                    }
                    else
                    {
                        o = await LoadAsync(dto.Id);
                        // Service prices belong to the customer: another customer means new prices.
                        if (o.CustomerId != customer.Id) dto.RefreshPrices = true;
                        o.SetHeader(customer.Id, dto.ExpectedDate, terms, dto.DeliveryAddress, dto.CustomerReference, dto.Notes, by);
                    }
                    var saved = o.Lines.ToDictionary(l => l.Id, l => l.ToPriced());
                    var (lines, totals, custom) = await _pricer.PriceAsync(dto, customer.Id, o.DocumentDate, saved, o.CurrentOverride);
                    o.SetLines(lines, totals, custom, dto.VatOverrideReason, by, DateTime.UtcNow);
                    await _uow.SaveChangesAsync();
                    return o.Id;
                });
            }
            catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException?.Message.Contains("IX_", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new SalesDomainException("Someone else saved at the same moment. Please try again.");
            }
        }

        public async Task SubmitAsync(int id)
        {
            Require(SalesPermissions.OrderManage);
            var o = await LoadAsync(id);
            o.Submit(_user.UserName, DateTime.UtcNow);
            await _uow.SaveChangesAsync();
        }

        public async Task<ApprovalResult> ApproveAsync(int id)
        {
            Require(SalesPermissions.OrderApprove);
            try
            {
                // Approving is when the customer has bought: the credit limit is checked, and a prospect becomes an Accounting customer.
                return await _uow.ExecuteInTransactionAsync(async () =>
                {
                    var o = await LoadAsync(id);
                    o.Approve(_user.UserName, _user.HasPermission(SalesPermissions.SelfApprove), DateTime.UtcNow);
                    var customer = await _pricer.CustomerAsync(o.CustomerId);
                    var warning = await CheckCreditAsync(o, customer);
                    await CustomerPromotion.EnsureAsync(_uow, _parties, o.CustomerId, _user.UserName);
                    return new ApprovalResult(warning);
                });
            }
            catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException?.Message.Contains("IX_", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new SalesDomainException("Someone else changed this order or its customer at the same moment. Please try again.");
            }
        }

        /// <summary>
        /// What the customer would owe or have committed, against the credit limit (0 = no limit): unpaid invoices less advances and credits (receipts
        /// and credit notes not matched yet), plus what open approved orders still have to invoice, plus this order. Refused or a warning, by the setting.
        /// </summary>
        private async Task<string?> CheckCreditAsync(SalesOrder order, Customer customer)
        {
            if (customer.CreditLimit <= 0) return null;
            var open = new[] { SalesOrderStatus.Approved, SalesOrderStatus.PartiallyDelivered, SalesOrderStatus.Delivered };
            var orders = await _uow.SalesOrders.Query().AsNoTracking()
                .Where(x => x.CustomerId == customer.Id && x.Id != order.Id && !x.IsDeleted && open.Contains(x.Status))
                .Select(x => new { x.Id, x.Total }).ToListAsync();
            var invoices = await _uow.SalesInvoices.Query().AsNoTracking()
                .Where(i => i.CustomerId == customer.Id && !i.IsDeleted && i.Status == SalesInvoiceStatus.Posted)
                .ToListAsync();
            var invoicedByOrder = invoices.GroupBy(i => i.SalesOrderId).ToDictionary(g => g.Key, g => g.Sum(i => i.Total));
            var committed = orders.Sum(o => Math.Max(0, o.Total - invoicedByOrder.GetValueOrDefault(o.Id)));
            var receipts = await _uow.CustomerReceipts.Query().AsNoTracking().Include(r => r.Allocations)
                .Where(r => r.CustomerId == customer.Id && !r.IsDeleted && r.Status == CustomerReceiptStatus.Posted).ToListAsync();
            // Money received and credit given, not matched yet (advances and customer credit), reduce what the customer owes.
            var credits = await _uow.CreditNotes.Query().AsNoTracking().Include(c => c.Allocations)
                .Where(c => c.CustomerId == customer.Id && !c.IsDeleted && c.Status == CreditStatus.Approved).ToListAsync();
            var unpaid = invoices.Sum(i => i.Unpaid) - receipts.Sum(r => r.Unallocated) - credits.Sum(c => c.Unallocated);
            var exposure = unpaid + committed + order.Total;
            if (exposure <= customer.CreditLimit) return null;

            var message = $"{customer.Name}'s credit limit is {customer.CreditLimit:N2}; unpaid invoices less advances and credits are {unpaid:N2}, open orders not invoiced yet "
                          + $"{committed:N2}, and this order is {order.Total:N2}.";
            var settings = await _uow.SalesSettings.Query().AsNoTracking().FirstOrDefaultAsync() ?? new SalesSettings();
            if (settings.CreditLimitAction == CreditLimitAction.Block) throw new SalesDomainException(message + " The order is over the limit and was not approved.");
            return message + " Approved over the limit.";
        }

        public async Task RejectAsync(int id, string reason)
        {
            Require(SalesPermissions.OrderApprove);
            var o = await LoadAsync(id);
            o.Reject(reason, _user.UserName);
            await _uow.SaveChangesAsync();
        }

        public async Task CancelAsync(int id, string reason)
        {
            Require(SalesPermissions.OrderManage);
            var o = await LoadAsync(id);
            o.Cancel(reason, _user.UserName);
            await _uow.SaveChangesAsync();
        }
    }
}
