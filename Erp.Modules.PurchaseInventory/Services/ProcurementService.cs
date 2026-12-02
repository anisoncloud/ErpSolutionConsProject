using Erp.Core.Contracts.Accounting;
using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Repositories;
using Erp.Modules.PurchaseInventory.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.PurchaseInventory.Services
{
    public interface IProcurementService
    {
        bool SuppliersAvailable { get; }
        Task<List<SupplierOptionDto>> ListSuppliersAsync();
        Task<List<RfqListItemDto>> ListRfqsAsync(RfqStatus? status, string? term);
        Task<RfqDetailsDto?> GetRfqAsync(int id);
        Task<RfqEditDto?> GetRfqForEditAsync(int id);
        Task<int> SaveRfqAsync(RfqEditDto dto);
        Task SendAsync(int id);
        Task CloseAsync(int id);
        Task CancelAsync(int id, string reason);
        Task<QuotationEditDto?> GetQuotationAsync(int rfqId, int? quotationId, int? supplierId);
        Task<int> SaveQuotationAsync(QuotationEditDto dto);
        Task AddNegotiationNoteAsync(int rfqId, int quotationId, string text);
        Task<ComparisonDto?> GetComparisonAsync(int rfqId);
        Task AwardAsync(int rfqId, int quotationId, string reason);
    }

    public class ProcurementService : IProcurementService
    {
        private readonly IPurchaseInventoryUnitOfWork _uow;
        private readonly IPurchaseInventoryUserContext _user;
        private readonly ISupplierQuery? _suppliers;

        public ProcurementService(IPurchaseInventoryUnitOfWork uow, IPurchaseInventoryUserContext user, ISupplierQuery? suppliers = null)
        {
            _uow = uow;
            _user = user;
            _suppliers = suppliers;
        }

        public bool SuppliersAvailable => _suppliers is not null;

        private void Require(string permission)
        {
            if (!_user.HasPermission(permission)) throw new PiDomainException("You do not have permission to do this.");
        }

        private ISupplierQuery RequireSuppliers() =>
            _suppliers ?? throw new PiDomainException("Suppliers come from Accounting, which is not available.");

        private IQueryable<Rfq> FullRfqs() =>
            _uow.Rfqs.Query().Include(r => r.Lines).Include(r => r.Suppliers)
                .Include(r => r.Quotations).ThenInclude(q => q.Lines)
                .Include(r => r.Quotations).ThenInclude(q => q.NegotiationNotes);

        private async Task<Rfq> LoadAsync(int id) =>
            await FullRfqs().FirstOrDefaultAsync(r => r.Id == id && !r.IsDeleted) ?? throw new PiDomainException("The RFQ was not found.");

        private async Task<Dictionary<int, Product>> ProductsAsync(IEnumerable<int> ids)
        {
            var list = ids.Distinct().ToList();
            return await _uow.Products.Query().AsNoTracking().Include(p => p.UnitOfMeasure)
                .Where(p => list.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        }

        private async Task<Dictionary<int, SupplierLookupDto>> SupplierNamesAsync(IEnumerable<int> ids)
        {
            var map = new Dictionary<int, SupplierLookupDto>();
            var list = ids.Distinct().ToList();
            if (_suppliers is not null && list.Count > 0)
                foreach (var s in await _suppliers.GetByIdsAsync(list)) map[s.Id] = s;
            return map;
        }

        private static string SupplierLabel(Dictionary<int, SupplierLookupDto> names, int id) =>
            names.TryGetValue(id, out var s) ? s.Name : $"Supplier #{id}";

        // ------------------------------------------------------------------ lists

        public async Task<List<SupplierOptionDto>> ListSuppliersAsync()
        {
            if (_suppliers is null) return new List<SupplierOptionDto>();
            return (await _suppliers.SearchAsync(null, activeOnly: true, take: 200)).Select(s => new SupplierOptionDto(s.Id, s.Code, s.Name)).ToList();
        }

        public async Task<List<RfqListItemDto>> ListRfqsAsync(RfqStatus? status, string? term)
        {
            var q = _uow.Rfqs.Query().AsNoTracking().Where(r => !r.IsDeleted);
            if (status is RfqStatus s) q = q.Where(r => r.Status == s);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                q = q.Where(r => r.Number.Contains(t) || r.Title.Contains(t));
            }
            return await q.OrderByDescending(r => r.Id).Take(500).Select(r => new RfqListItemDto
            {
                Id = r.Id, Number = r.Number, Title = r.Title, Status = r.Status, ResponseDueDate = r.ResponseDueDate,
                LineCount = r.Lines.Count, SupplierCount = r.Suppliers.Count, QuotationCount = r.Quotations.Count
            }).ToListAsync();
        }

        // ---------------------------------------------------------------- details

        public async Task<RfqDetailsDto?> GetRfqAsync(int id)
        {
            var rfq = await FullRfqs().AsNoTracking().FirstOrDefaultAsync(r => r.Id == id && !r.IsDeleted);
            if (rfq is null) return null;
            var products = await ProductsAsync(rfq.Lines.Select(l => l.ProductId));
            var names = await SupplierNamesAsync(rfq.Suppliers.Select(s => s.SupplierId));
            return new RfqDetailsDto
            {
                Id = rfq.Id, Number = rfq.Number, Title = rfq.Title, Description = rfq.Description, Status = rfq.Status,
                IssueDate = rfq.IssueDate, ResponseDueDate = rfq.ResponseDueDate, CancelReason = rfq.CancelReason,
                AwardedQuotationId = rfq.AwardedQuotationId, AwardReason = rfq.AwardReason, AwardedBy = rfq.AwardedBy, AwardedAt = rfq.AwardedAt,
                Lines = rfq.Lines.OrderBy(l => l.Id).Select(l => new RfqLineViewDto
                {
                    Id = l.Id, ProductId = l.ProductId, Quantity = l.Quantity, Specification = l.Specification,
                    ProductCode = products.GetValueOrDefault(l.ProductId)?.Code ?? "?", ProductName = products.GetValueOrDefault(l.ProductId)?.Name ?? "?",
                    UnitCode = products.GetValueOrDefault(l.ProductId)?.UnitOfMeasure?.Code
                }).ToList(),
                Suppliers = rfq.Suppliers.OrderBy(s => s.Id).Select(s =>
                {
                    var quote = rfq.Quotations.FirstOrDefault(x => x.SupplierId == s.SupplierId);
                    return new RfqSupplierViewDto
                    {
                        SupplierId = s.SupplierId, Name = SupplierLabel(names, s.SupplierId),
                        QuotationId = quote?.Id, QuotationTotal = quote?.Total, QuotationStatus = quote?.Status
                    };
                }).ToList()
            };
        }

        public async Task<RfqEditDto?> GetRfqForEditAsync(int id)
        {
            var rfq = await FullRfqs().AsNoTracking().FirstOrDefaultAsync(r => r.Id == id && !r.IsDeleted);
            if (rfq is null) return null;
            return new RfqEditDto
            {
                Id = rfq.Id, Number = rfq.Number, Title = rfq.Title, Description = rfq.Description, ResponseDueDate = rfq.ResponseDueDate,
                Lines = rfq.Lines.OrderBy(l => l.Id).Select(l => new RfqLineEditDto { Id = l.Id, ProductId = l.ProductId, Quantity = l.Quantity, Specification = l.Specification }).ToList(),
                SupplierIds = rfq.Suppliers.Select(s => s.SupplierId).ToList()
            };
        }

        // ------------------------------------------------------------------- save

        private Task<string> NextNumberAsync(string key, string prefix, DateTime today) =>
            DocumentNumbers.NextAsync(_uow, key, prefix, today, _user.UserName);

        public async Task<int> SaveRfqAsync(RfqEditDto dto)
        {
            Require(PurchaseInventoryPermissions.RfqManage);
            var today = DateTime.Today;
            var by = _user.UserName;
            var lines = dto.Lines.Where(l => l.ProductId != 0).Select(l => new RfqLineInput(l.ProductId, l.Quantity, l.Specification)).ToList();

            // Everything referenced must exist and be usable before the document is touched.
            var products = await ProductsAsync(lines.Select(l => l.ProductId));
            foreach (var l in lines)
            {
                var p = products.GetValueOrDefault(l.ProductId);
                if (p is null || p.IsDeleted) throw new PiDomainException("A product on the RFQ was not found.");
            }
            var chosen = dto.SupplierIds.Where(i => i > 0).Distinct().ToList();
            var known = await SupplierNamesAsync(chosen);
            RequireSuppliers();
            foreach (var id in chosen)
                if (!known.TryGetValue(id, out var s) || !s.IsActive) throw new PiDomainException("An invited supplier was not found or is inactive.");

            try
            {
                return await _uow.ExecuteInTransactionAsync(async () =>
                {
                    Rfq rfq;
                    if (dto.Id == 0)
                    {
                        var number = await NextNumberAsync("RFQ", "RFQ", today);
                        rfq = Rfq.Create(number, dto.Title, dto.Description, dto.ResponseDueDate, today, by);
                        await _uow.Rfqs.AddAsync(rfq);
                    }
                    else
                    {
                        rfq = await LoadAsync(dto.Id);
                        rfq.SetHeader(dto.Title, dto.Description, dto.ResponseDueDate, today, by);
                    }
                    rfq.SetLines(lines, by);
                    rfq.SetSuppliers(chosen, by);
                    await _uow.SaveChangesAsync();   // the new id exists only after the insert
                    return rfq.Id;
                });
            }
            catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException?.Message.Contains("IX_Sequence", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new PiDomainException("Someone else saved at the same moment. Please try again.");
            }
        }

        public async Task SendAsync(int id)
        {
            Require(PurchaseInventoryPermissions.RfqManage);
            var rfq = await LoadAsync(id);
            rfq.Send(DateTime.Today, _user.UserName);
            await _uow.SaveChangesAsync();
        }

        public async Task CloseAsync(int id)
        {
            Require(PurchaseInventoryPermissions.RfqManage);
            var rfq = await LoadAsync(id);
            rfq.Close(_user.UserName);
            await _uow.SaveChangesAsync();
        }

        public async Task CancelAsync(int id, string reason)
        {
            Require(PurchaseInventoryPermissions.RfqManage);
            var rfq = await LoadAsync(id);
            rfq.Cancel(reason, _user.UserName);
            await _uow.SaveChangesAsync();
        }

        // -------------------------------------------------------------- quotations

        public async Task<QuotationEditDto?> GetQuotationAsync(int rfqId, int? quotationId, int? supplierId)
        {
            var rfq = await FullRfqs().AsNoTracking().FirstOrDefaultAsync(r => r.Id == rfqId && !r.IsDeleted);
            if (rfq is null) return null;
            var quote = quotationId is int qid ? rfq.Quotations.FirstOrDefault(q => q.Id == qid) : null;
            if (quotationId is not null && quote is null) return null;
            var sid = quote?.SupplierId ?? supplierId ?? 0;
            if (rfq.Suppliers.All(s => s.SupplierId != sid)) return null;

            var products = await ProductsAsync(rfq.Lines.Select(l => l.ProductId));
            var names = await SupplierNamesAsync(new[] { sid });
            var dto = new QuotationEditDto
            {
                Id = quote?.Id ?? 0, RfqId = rfq.Id, SupplierId = sid, SupplierName = SupplierLabel(names, sid),
                Reference = quote?.Reference, QuotationDate = quote?.QuotationDate ?? DateTime.Today, ValidUntil = quote?.ValidUntil,
                PaymentTermsDays = quote?.PaymentTermsDays ?? names.GetValueOrDefault(sid)?.PaymentTermsDays ?? 0,
                LeadTimeDays = quote?.LeadTimeDays ?? 0, Notes = quote?.Notes, Status = quote?.Status ?? QuotationStatus.Received
            };
            foreach (var l in rfq.Lines.OrderBy(l => l.Id))
            {
                var p = products.GetValueOrDefault(l.ProductId);
                var ql = quote?.Lines.FirstOrDefault(x => x.RfqLineId == l.Id);
                dto.Lines.Add(new QuotationLineEditDto
                {
                    RfqLineId = l.Id, ProductLabel = $"{p?.Code} - {p?.Name}", RfqQuantity = l.Quantity,
                    UnitPrice = ql?.UnitPrice, Quantity = ql?.Quantity ?? l.Quantity, Remarks = ql?.Remarks
                });
            }
            if (quote is not null)
                dto.NegotiationNotes = quote.NegotiationNotes.OrderBy(n => n.Id)
                    .Select(n => new NegotiationNoteDto { At = n.CreatedAt, By = n.CreatedBy, Text = n.Text, IsSystem = n.IsSystem }).ToList();
            return dto;
        }

        public async Task<int> SaveQuotationAsync(QuotationEditDto dto)
        {
            Require(PurchaseInventoryPermissions.RfqManage);
            var rfq = await LoadAsync(dto.RfqId);
            var input = new QuotationInput(dto.Reference, dto.QuotationDate, dto.ValidUntil, dto.PaymentTermsDays, dto.LeadTimeDays, dto.Notes,
                dto.Lines.Where(l => l.UnitPrice is not null)
                         .Select(l => new QuotationLineInput(l.RfqLineId, l.UnitPrice!.Value, l.Quantity ?? l.RfqQuantity, l.Remarks)).ToList());
            if (dto.Id == 0)
            {
                var q = rfq.RecordQuotation(dto.SupplierId, input, DateTime.Today, _user.UserName);
                await _uow.SaveChangesAsync();
                return q.Id;
            }
            rfq.ReviseQuotation(dto.Id, input, DateTime.Today, _user.UserName);
            await _uow.SaveChangesAsync();
            return dto.Id;
        }

        public async Task AddNegotiationNoteAsync(int rfqId, int quotationId, string text)
        {
            Require(PurchaseInventoryPermissions.RfqManage);
            var rfq = await LoadAsync(rfqId);
            rfq.AddNegotiationNote(quotationId, text, _user.UserName);
            await _uow.SaveChangesAsync();
        }

        // ---------------------------------------------------------- comparison/award

        public async Task<ComparisonDto?> GetComparisonAsync(int rfqId)
        {
            var rfq = await FullRfqs().AsNoTracking().FirstOrDefaultAsync(r => r.Id == rfqId && !r.IsDeleted);
            if (rfq is null) return null;
            var products = await ProductsAsync(rfq.Lines.Select(l => l.ProductId));
            var names = await SupplierNamesAsync(rfq.Quotations.Select(q => q.SupplierId));
            var lines = rfq.Lines.OrderBy(l => l.Id).Select(l =>
            {
                var p = products.GetValueOrDefault(l.ProductId);
                return new CompareLineInput(l.Id, $"{p?.Code} - {p?.Name}", p?.UnitOfMeasure?.Code, l.Quantity);
            }).ToList();
            var quotes = rfq.Quotations.OrderBy(q => q.Id).Select(q => new CompareQuoteInput(
                q.Id, q.SupplierId, SupplierLabel(names, q.SupplierId), q.Reference, q.PaymentTermsDays, q.LeadTimeDays, q.ValidUntil, q.Status,
                q.Lines.Select(l => new CompareCellInput(l.RfqLineId, l.UnitPrice, l.Quantity)).ToList())).ToList();
            return ComparisonBuilder.Build(rfq.Id, lines, quotes, DateTime.Today);
        }

        public async Task AwardAsync(int rfqId, int quotationId, string reason)
        {
            Require(PurchaseInventoryPermissions.RfqAward);
            await _uow.ExecuteInTransactionAsync(async () =>
            {
                var rfq = await LoadAsync(rfqId);
                var today = DateTime.Today;
                rfq.Award(quotationId, reason, today, _user.UserName);

                // Track the winning prices on the product: update the supplier link, or create it if the product had none for this supplier.
                var winner = rfq.Quotations.First(q => q.Id == quotationId);
                var productByLine = rfq.Lines.ToDictionary(l => l.Id, l => l.ProductId);
                var productIds = productByLine.Values.ToList();
                var links = await _uow.SupplierProducts.Query()
                    .Where(s => s.SupplierId == winner.SupplierId && productIds.Contains(s.ProductId) && !s.IsDeleted).ToListAsync();
                foreach (var line in winner.Lines)
                {
                    var productId = productByLine[line.RfqLineId];
                    var link = links.FirstOrDefault(s => s.ProductId == productId);
                    if (link is null)
                    {
                        link = new SupplierProduct { ProductId = productId, SupplierId = winner.SupplierId, CreatedBy = _user.UserName };
                        await _uow.SupplierProducts.AddAsync(link);
                    }
                    else { link.UpdatedBy = _user.UserName; link.UpdatedAt = DateTime.UtcNow; }
                    link.LastPrice = line.UnitPrice;
                    link.LastPriceDate = today;
                    link.LeadTimeDays = winner.LeadTimeDays;
                }
                return true;
            });
        }
    }
}
