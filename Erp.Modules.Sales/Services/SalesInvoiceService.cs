using Erp.Core.Contracts.Accounting;
using Erp.Core.Contracts.Inventory;
using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Repositories;
using Erp.Modules.Sales.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Sales.Services
{
    /// <summary>
    /// Sales invoices (INV-) for one order: delivered goods and ordered services not invoiced yet, at the order's prices. Posting
    /// recalculates the invoice against the order as it is then, counts it on the order and makes the buyer an Accounting customer,
    /// in one transaction. The invoice reaches Accounting from the Send to Accounting page, with its VAT as charged.
    /// </summary>
    public interface ISalesInvoiceService
    {
        Task<List<DocumentListItemDto>> ListAsync(string? term, SalesInvoiceStatus? status);
        Task<DocumentViewDto?> GetAsync(int id);
        Task<List<InvoiceRefDto>> ListForOrderAsync(int orderId);
        /// <summary>True when something on the order can be invoiced.</summary>
        Task<bool> CanInvoiceAsync(int orderId);
        Task<InvoiceEditDto> NewForOrderAsync(int orderId);
        Task<InvoiceEditDto?> GetForEditAsync(int id);
        Task FillAsync(InvoiceEditDto dto);
        Task<int> SaveAsync(InvoiceEditDto dto);
        Task PostAsync(int id);
        Task CancelAsync(int id, string reason);
    }

    public class SalesInvoiceService : ISalesInvoiceService
    {
        private readonly ISalesUnitOfWork _uow;
        private readonly ISalesUserContext _user;
        private readonly ISalesCustomerPartyService? _parties;

        public SalesInvoiceService(ISalesUnitOfWork uow, ISalesUserContext user, ISalesCustomerPartyService? parties = null)
        {
            _uow = uow;
            _user = user;
            _parties = parties;
        }

        private static readonly SalesOrderStatus[] Invoiceable =
            { SalesOrderStatus.Approved, SalesOrderStatus.PartiallyDelivered, SalesOrderStatus.Delivered, SalesOrderStatus.Closed };

        private void Require(string permission)
        {
            if (!_user.HasPermission(permission)) throw new SalesDomainException("You do not have permission to do this.");
        }

        private async Task<SalesInvoice> LoadAsync(int id) =>
            await _uow.SalesInvoices.Query().Include(i => i.Lines).Include(i => i.VatLines).FirstOrDefaultAsync(i => i.Id == id && !i.IsDeleted)
            ?? throw new SalesDomainException("The invoice was not found.");

        private async Task<SalesOrder> LoadOrderAsync(int id) =>
            await _uow.SalesOrders.Query().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == id && !o.IsDeleted)
            ?? throw new SalesDomainException("The order was not found.");

        private static void RequireInvoiceable(SalesOrder order)
        {
            if (!Invoiceable.Contains(order.Status)) throw new SalesDomainException("Only an approved order can be invoiced.");
        }

        /// <summary>Net and VAT of the order's posted invoices, which a typed VAT amount is shared against.</summary>
        private async Task<(decimal Net, decimal Vat)> PostedAsync(int orderId, int exceptId)
        {
            var rows = await _uow.SalesInvoices.Query().AsNoTracking()
                .Where(i => i.SalesOrderId == orderId && i.Id != exceptId && !i.IsDeleted && i.Status == SalesInvoiceStatus.Posted)
                .Select(i => new { i.Net, i.Vat }).ToListAsync();
            return (rows.Sum(r => r.Net), rows.Sum(r => r.Vat));
        }

        public async Task<List<DocumentListItemDto>> ListAsync(string? term, SalesInvoiceStatus? status)
        {
            var q = _uow.SalesInvoices.Query().AsNoTracking().Where(i => !i.IsDeleted);
            if (status is SalesInvoiceStatus st) q = q.Where(i => i.Status == st);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                var customers = _uow.Customers.Query().Where(c => c.Name.Contains(t) || c.Code.Contains(t)).Select(c => c.Id);
                var orders = _uow.SalesOrders.Query().Where(o => o.Number.Contains(t)).Select(o => o.Id);
                q = q.Where(i => i.Number.Contains(t) || customers.Contains(i.CustomerId) || orders.Contains(i.SalesOrderId));
            }
            var rows = await q.OrderByDescending(i => i.Id).Take(500).ToListAsync();
            var names = await DocumentViews.CustomerNamesAsync(_uow, rows.Select(r => r.CustomerId));
            return rows.Select(i => new DocumentListItemDto
            {
                Id = i.Id, Number = i.Number, DocumentDate = i.DocumentDate, CustomerName = names.GetValueOrDefault(i.CustomerId)?.Name ?? "",
                Status = StatusText.Of(i), Total = i.Total, DueOrValidDate = i.DueDate
            }).ToList();
        }

        public async Task<DocumentViewDto?> GetAsync(int id)
        {
            var i = await _uow.SalesInvoices.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (i is null) return null;
            var order = await _uow.SalesOrders.Query().AsNoTracking().FirstAsync(o => o.Id == i.SalesOrderId);
            var dto = await DocumentViews.MapAsync(_uow, i, i.Lines, StatusText.Of(i));
            dto.InvoiceOrderId = order.Id; dto.OrderNumber = order.Number; dto.DueDate = i.DueDate; dto.PaymentTermsDays = order.PaymentTermsDays;
            dto.CustomerReference = order.CustomerReference; dto.DeliveryAddress = order.DeliveryAddress;
            dto.PostedBy = i.PostedBy; dto.PostedAt = i.PostedAt; dto.CancelReason = i.CancelReason;
            dto.PaidAmount = i.PaidAmount; dto.Unpaid = i.Unpaid;
            return dto;
        }

        public async Task<List<InvoiceRefDto>> ListForOrderAsync(int orderId) =>
            (await _uow.SalesInvoices.Query().AsNoTracking().Where(i => i.SalesOrderId == orderId && !i.IsDeleted).OrderBy(i => i.Id).ToListAsync())
                .Select(i => new InvoiceRefDto(i.Id, i.Number, i.DocumentDate, StatusText.Of(i), i.Total)).ToList();

        public async Task<bool> CanInvoiceAsync(int orderId)
        {
            var order = await _uow.SalesOrders.Query().AsNoTracking().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted);
            return order is not null && Invoiceable.Contains(order.Status) && order.Lines.Any(l => SalesOrder.Invoiceable(l) > 0);
        }

        /// <summary>A form with every line that can be invoiced, at what is left to invoice.</summary>
        public async Task<InvoiceEditDto> NewForOrderAsync(int orderId)
        {
            var order = await _uow.SalesOrders.Query().AsNoTracking().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted)
                        ?? throw new SalesDomainException("The order was not found.");
            RequireInvoiceable(order);
            var dto = new InvoiceEditDto { SalesOrderId = order.Id };
            dto.Lines = order.Lines.Where(l => SalesOrder.Invoiceable(l) > 0).OrderBy(l => l.Id)
                .Select(l => new InvoiceLineEditDto { SalesOrderLineId = l.Id, Quantity = SalesOrder.Invoiceable(l) }).ToList();
            if (dto.Lines.Count == 0) throw new SalesDomainException("Nothing on this order is delivered and not invoiced yet.");
            await FillAsync(dto);
            return dto;
        }

        public async Task<InvoiceEditDto?> GetForEditAsync(int id)
        {
            var i = await _uow.SalesInvoices.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (i is null) return null;
            var order = await _uow.SalesOrders.Query().AsNoTracking().Include(o => o.Lines).FirstAsync(o => o.Id == i.SalesOrderId);
            var dto = new InvoiceEditDto { Id = i.Id, SalesOrderId = i.SalesOrderId, InvoiceDate = i.DocumentDate, Notes = i.Notes };
            // Every line that can still be invoiced, with this invoice's quantity where it has one.
            dto.Lines = order.Lines.Where(l => SalesOrder.Invoiceable(l) > 0 || i.Lines.Any(x => x.SalesOrderLineId == l.Id)).OrderBy(l => l.Id)
                .Select(l => new InvoiceLineEditDto { SalesOrderLineId = l.Id, Quantity = i.Lines.FirstOrDefault(x => x.SalesOrderLineId == l.Id)?.Quantity ?? 0 })
                .ToList();
            await FillAsync(dto);
            return dto;
        }

        public async Task FillAsync(InvoiceEditDto dto)
        {
            var order = await _uow.SalesOrders.Query().AsNoTracking().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == dto.SalesOrderId);
            if (order is null) return;
            dto.OrderNumber = order.Number;
            dto.PaymentTermsDays = order.PaymentTermsDays;
            dto.OrderVatOverridden = order.VatOverridden;
            dto.CustomerName = (await DocumentViews.CustomerNamesAsync(_uow, new[] { order.CustomerId })).GetValueOrDefault(order.CustomerId)?.Name;
            foreach (var l in dto.Lines)
            {
                var ol = order.Lines.FirstOrDefault(x => x.Id == l.SalesOrderLineId);
                if (ol is null) continue;
                l.ProductCode = ol.ProductCode; l.ProductName = ol.ProductName; l.UnitCode = ol.UnitCode; l.Kind = ol.Kind; l.UnitPrice = ol.UnitPrice;
                l.Ordered = ol.Quantity; l.Delivered = ol.Kind == CatalogItemKind.Service ? ol.Quantity : ol.DeliveredQuantity;
                l.Invoiced = ol.InvoicedQuantity; l.ToInvoice = SalesOrder.Invoiceable(ol);
            }
        }

        private static Dictionary<int, decimal> Quantities(IEnumerable<InvoiceLineEditDto> lines)
        {
            var list = lines.Where(l => l.Quantity != 0).ToList();
            if (list.Select(l => l.SalesOrderLineId).Distinct().Count() != list.Count) throw new SalesDomainException("An order line can appear only once.");
            return list.ToDictionary(l => l.SalesOrderLineId, l => l.Quantity);
        }

        public async Task<int> SaveAsync(InvoiceEditDto dto)
        {
            Require(SalesPermissions.InvoiceManage);
            var by = _user.UserName;
            var today = DateTime.Today;
            var quantities = Quantities(dto.Lines);
            return await InTransactionAsync(async () =>
            {
                SalesInvoice invoice;
                SalesOrder order;
                if (dto.Id == 0)
                {
                    order = await LoadOrderAsync(dto.SalesOrderId);
                    RequireInvoiceable(order);
                    invoice = SalesInvoice.Create(await DocumentNumbers.NextAsync(_uow, "INV", "INV", today, by), order, dto.InvoiceDate, dto.Notes, today, by);
                    await _uow.SalesInvoices.AddAsync(invoice);
                }
                else
                {
                    invoice = await LoadAsync(dto.Id);
                    order = await LoadOrderAsync(invoice.SalesOrderId);
                    invoice.SetHeader(order, dto.InvoiceDate, dto.Notes, today, by);
                }
                invoice.SetLines(InvoiceCalculator.Calculate(order, quantities, await PostedAsync(order.Id, invoice.Id)), order, by);
                await _uow.SaveChangesAsync();
                return invoice.Id;
            });
        }

        public async Task PostAsync(int id)
        {
            Require(SalesPermissions.InvoicePost);
            var by = _user.UserName;
            await InTransactionAsync(async () =>
            {
                var invoice = await LoadAsync(id);
                var order = await LoadOrderAsync(invoice.SalesOrderId);
                RequireInvoiceable(order);
                // Worked out again against the order as it is now (another invoice may have been posted since this one was saved).
                var quantities = invoice.Lines.ToDictionary(l => l.SalesOrderLineId, l => l.Quantity);
                invoice.SetLines(InvoiceCalculator.Calculate(order, quantities, await PostedAsync(order.Id, invoice.Id)), order, by);
                foreach (var line in invoice.Lines) order.RegisterInvoice(line.SalesOrderLineId, line.Quantity);
                var partyId = await CustomerPromotion.EnsureAsync(_uow, _parties, invoice.CustomerId, by);
                invoice.Post(partyId, DateTime.UtcNow, by);
                await _uow.SaveChangesAsync();
                return invoice.Id;
            });
        }

        public async Task CancelAsync(int id, string reason)
        {
            Require(SalesPermissions.InvoiceManage);
            var invoice = await LoadAsync(id);
            invoice.Cancel(reason, _user.UserName);
            await _uow.SaveChangesAsync();
        }

        private async Task<T> InTransactionAsync<T>(Func<Task<T>> work)
        {
            try
            {
                return await _uow.ExecuteInTransactionAsync(work);
            }
            catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException?.Message.Contains("IX_", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new SalesDomainException("Someone else changed this invoice or its order at the same moment. Please try again.");
            }
        }
    }
}
