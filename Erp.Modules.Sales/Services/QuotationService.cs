using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Repositories;
using Erp.Modules.Sales.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Sales.Services
{
    /// <summary>Quotations (SQ-): drafted, sent, then accepted (a draft order at the quoted prices) or rejected.</summary>
    public interface IQuotationService
    {
        Task<List<DocumentListItemDto>> ListAsync(string? term, string? status);
        Task<DocumentViewDto?> GetAsync(int id);
        Task<QuotationEditDto?> GetForEditAsync(int id);
        Task<int> SaveAsync(QuotationEditDto dto);
        Task SendAsync(int id);
        /// <summary>Creates a draft sales order with the quotation's lines and prices; returns its id.</summary>
        Task<int> AcceptAsync(int id);
        Task RejectAsync(int id, string reason);
        Task CancelAsync(int id, string reason);
    }

    public class QuotationService : IQuotationService
    {
        private readonly ISalesUnitOfWork _uow;
        private readonly ISalesUserContext _user;
        private readonly DocumentPricer _pricer;

        public QuotationService(ISalesUnitOfWork uow, ISalesUserContext user, IPricingService pricing)
        {
            _uow = uow;
            _user = user;
            _pricer = new DocumentPricer(uow, user, pricing);
        }

        private void Require(string permission)
        {
            if (!_user.HasPermission(permission)) throw new SalesDomainException("You do not have permission to do this.");
        }

        private async Task<Quotation> LoadAsync(int id) =>
            await _uow.Quotations.Query().Include(q => q.Lines).FirstOrDefaultAsync(q => q.Id == id && !q.IsDeleted)
            ?? throw new SalesDomainException("The quotation was not found.");

        public async Task<List<DocumentListItemDto>> ListAsync(string? term, string? status)
        {
            var today = DateTime.Today;
            var q = _uow.Quotations.Query().AsNoTracking().Where(x => !x.IsDeleted);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                var customers = _uow.Customers.Query().Where(c => c.Name.Contains(t) || c.Code.Contains(t)).Select(c => c.Id);
                q = q.Where(x => x.Number.Contains(t) || customers.Contains(x.CustomerId));
            }
            var rows = await q.OrderByDescending(x => x.Id).Take(500).ToListAsync();
            var names = await DocumentViews.CustomerNamesAsync(_uow, rows.Select(r => r.CustomerId));
            return rows.Select(x => new DocumentListItemDto
                {
                    Id = x.Id, Number = x.Number, DocumentDate = x.DocumentDate, CustomerName = names.GetValueOrDefault(x.CustomerId)?.Name ?? "",
                    Status = StatusText.Of(x, today), Total = x.Total, DueOrValidDate = x.ValidUntil
                })
                .Where(x => string.IsNullOrEmpty(status) || x.Status == status).ToList();
        }

        public async Task<DocumentViewDto?> GetAsync(int id)
        {
            var q = await _uow.Quotations.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (q is null) return null;
            var dto = await DocumentViews.MapAsync(_uow, q, q.Lines, StatusText.Of(q, DateTime.Today));
            dto.ValidUntil = q.ValidUntil;
            dto.IsExpired = q.IsExpired(DateTime.Today);
            dto.SalesOrderId = q.SalesOrderId;
            dto.RejectReason = q.RejectReason;
            dto.CancelReason = q.CancelReason;
            return dto;
        }

        public async Task<QuotationEditDto?> GetForEditAsync(int id)
        {
            var q = await _uow.Quotations.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (q is null) return null;
            var dto = new QuotationEditDto { ValidUntil = q.ValidUntil };
            DocumentViews.FillEdit(dto, q, q.Lines);
            return dto;
        }

        public async Task<int> SaveAsync(QuotationEditDto dto)
        {
            Require(SalesPermissions.QuotationManage);
            var by = _user.UserName;
            var today = DateTime.Today;
            var customer = await _pricer.CustomerAsync(dto.CustomerId);
            var settings = await _uow.SalesSettings.Query().AsNoTracking().FirstOrDefaultAsync() ?? new SalesSettings();
            try
            {
                return await _uow.ExecuteInTransactionAsync(async () =>
                {
                    Quotation q;
                    var validUntil = dto.ValidUntil ?? today.AddDays(settings.QuotationValidDays);
                    if (dto.Id == 0)
                    {
                        q = Quotation.Create(await DocumentNumbers.NextAsync(_uow, "SQ", "SQ", today, by), customer.Id, today, validUntil, dto.Notes, by);
                        await _uow.Quotations.AddAsync(q);
                    }
                    else
                    {
                        q = await LoadAsync(dto.Id);
                        // Service prices belong to the customer: another customer means new prices.
                        if (q.CustomerId != customer.Id) dto.RefreshPrices = true;
                        q.SetHeader(customer.Id, validUntil, dto.Notes, by);
                    }
                    // Prices are those of the quotation's date; a saved line keeps its price.
                    var saved = q.Lines.ToDictionary(l => l.Id, l => l.ToPriced());
                    var (lines, totals, custom) = await _pricer.PriceAsync(dto, customer.Id, q.DocumentDate, saved, q.CurrentOverride);
                    q.SetLines(lines, totals, custom, dto.VatOverrideReason, by, DateTime.UtcNow);
                    await _uow.SaveChangesAsync();
                    return q.Id;
                });
            }
            catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException?.Message.Contains("IX_", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new SalesDomainException("Someone else saved at the same moment. Please try again.");
            }
        }

        public async Task SendAsync(int id)
        {
            Require(SalesPermissions.QuotationManage);
            var q = await LoadAsync(id);
            q.Send(DateTime.Today, _user.UserName);
            await _uow.SaveChangesAsync();
        }

        public async Task<int> AcceptAsync(int id)
        {
            Require(SalesPermissions.QuotationManage);
            Require(SalesPermissions.OrderManage);
            var by = _user.UserName;
            var today = DateTime.Today;
            try
            {
                return await _uow.ExecuteInTransactionAsync(async () =>
                {
                    var q = await LoadAsync(id);
                    var customer = await _pricer.CustomerAsync(q.CustomerId);
                    // The order keeps the quoted prices, VAT and any custom VAT.
                    var order = SalesOrder.Create(await DocumentNumbers.NextAsync(_uow, "SO", "SO", today, by), customer.Id, today, null,
                        customer.PaymentTermsDays, customer.Address, null, q.Notes, by, quotationId: q.Id);
                    var lines = q.Lines.OrderBy(l => l.Id).Select(l => l.ToPriced()).ToList();
                    var totals = VatCalculator.Calculate(
                        lines.Select(l => new VatLineInput(l.Quantity, l.UnitPrice, l.PriceIncludesVat, l.VatRatePercent, l.Discount)).ToList(),
                        VatRounding.PerRate, q.CurrentOverride);
                    order.SetLines(lines, totals, q.CurrentOverride, q.VatOverrideReason, q.VatOverrideBy, q.VatOverrideAt ?? DateTime.UtcNow);
                    await _uow.SalesOrders.AddAsync(order);
                    await _uow.SaveChangesAsync();
                    q.Accept(order.Id, today, by);
                    await _uow.SaveChangesAsync();
                    return order.Id;
                });
            }
            catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException?.Message.Contains("IX_", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new SalesDomainException("Someone else changed this quotation at the same moment. Please try again.");
            }
        }

        public async Task RejectAsync(int id, string reason)
        {
            Require(SalesPermissions.QuotationManage);
            var q = await LoadAsync(id);
            q.Reject(reason, _user.UserName);
            await _uow.SaveChangesAsync();
        }

        public async Task CancelAsync(int id, string reason)
        {
            Require(SalesPermissions.QuotationManage);
            var q = await LoadAsync(id);
            q.Cancel(reason, _user.UserName);
            await _uow.SaveChangesAsync();
        }
    }

    /// <summary>Mapping shared by the quotation and order services.</summary>
    internal static class DocumentViews
    {
        public static async Task<Dictionary<int, Customer>> CustomerNamesAsync(ISalesUnitOfWork uow, IEnumerable<int> ids)
        {
            var list = ids.Distinct().ToList();
            return await uow.Customers.Query().AsNoTracking().Where(c => list.Contains(c.Id)).ToDictionaryAsync(c => c.Id);
        }

        public static async Task<DocumentViewDto> MapAsync(ISalesUnitOfWork uow, SalesDocument d, IEnumerable<SalesLine> lines, string status)
        {
            var customer = (await CustomerNamesAsync(uow, new[] { d.CustomerId })).GetValueOrDefault(d.CustomerId);
            return new DocumentViewDto
            {
                Id = d.Id, Number = d.Number, Status = status, CustomerId = d.CustomerId, CustomerCode = customer?.Code ?? "",
                CustomerName = customer?.Name ?? "", CustomerIsProspect = customer?.IsProspect ?? false, DocumentDate = d.DocumentDate, Notes = d.Notes,
                Net = d.Net, CalculatedVat = d.CalculatedVat, Vat = d.Vat, Total = d.Total, VatOverridden = d.VatOverridden,
                VatOverrideRate = d.VatOverrideRate, VatOverrideAmount = d.VatOverrideAmount, VatOverrideReason = d.VatOverrideReason,
                VatOverrideBy = d.VatOverrideBy, VatByRate = d.VatByRate(), CreatedBy = d.CreatedBy, CreatedAt = d.CreatedAt,
                Lines = lines.OrderBy(l => l.Id).Select(l => new DocumentLineDto
                {
                    Id = l.Id, ProductId = l.ProductId, ProductCode = l.ProductCode, ProductName = l.ProductName, UnitCode = l.UnitCode, Kind = l.Kind,
                    Quantity = l.Quantity, UnitPrice = l.UnitPrice, PriceIncludesVat = l.PriceIncludesVat, Discount = l.Discount,
                    VatRatePercent = l.VatRatePercent, Net = l.Net, Vat = l.Vat, Total = l.Total,
                    DeliveredQuantity = (l as SalesOrderLine)?.DeliveredQuantity ?? 0, InvoicedQuantity = (l as SalesOrderLine)?.InvoicedQuantity ?? 0
                }).ToList()
            };
        }

        public static void FillEdit(DocumentEditDto dto, SalesDocument d, IEnumerable<SalesLine> lines)
        {
            dto.Id = d.Id; dto.CustomerId = d.CustomerId; dto.Notes = d.Notes;
            dto.VatOverrideRate = d.VatOverrideRate; dto.VatOverrideAmount = d.VatOverrideAmount; dto.VatOverrideReason = d.VatOverrideReason;
            dto.Lines = lines.OrderBy(l => l.Id).Select(l => new DocumentLineEditDto { LineId = l.Id, ProductId = l.ProductId, Quantity = l.Quantity, Discount = l.Discount }).ToList();
        }
    }
}
