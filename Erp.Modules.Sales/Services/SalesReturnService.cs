using Erp.Core.Contracts.Inventory;
using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Repositories;
using Erp.Modules.Sales.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Sales.Services
{
    /// <summary>
    /// Sales returns (SR-): goods coming back against a posted invoice, into one warehouse. Draft, submitted, approved by someone else; approving
    /// puts the goods back into stock at the cost they left with (on the server's date) and creates the approved credit note for the same lines,
    /// in one transaction.
    /// </summary>
    public interface ISalesReturnService
    {
        bool Available { get; }
        Task<List<CreditListItemDto>> ListAsync(string? term, CreditStatus? status);
        Task<CreditDocDto?> GetAsync(int id);
        Task<ReturnEditDto> NewForInvoiceAsync(int invoiceId);
        Task<ReturnEditDto?> GetForEditAsync(int id);
        Task FillAsync(ReturnEditDto dto);
        Task<int> SaveAsync(ReturnEditDto dto);
        Task SubmitAsync(int id);
        Task ApproveAsync(int id);
        Task RejectAsync(int id, string reason);
        Task CancelAsync(int id, string reason);
        Task<IReadOnlyList<StockWarehouseDto>> ListWarehousesAsync();
    }

    public class SalesReturnService : ISalesReturnService
    {
        private readonly ISalesUnitOfWork _uow;
        private readonly ISalesUserContext _user;
        private readonly IStockService? _stock;

        public SalesReturnService(ISalesUnitOfWork uow, ISalesUserContext user, IStockService? stock = null)
        {
            _uow = uow;
            _user = user;
            _stock = stock;
        }

        public bool Available => _stock is not null;

        private IStockService Stock => _stock ?? throw new SalesDomainException("Stock (Purchase & Inventory) is not available.");

        private void Require(string permission)
        {
            if (!_user.HasPermission(permission)) throw new SalesDomainException("You do not have permission to do this.");
        }

        private async Task<SalesReturn> LoadAsync(int id) =>
            await _uow.SalesReturns.Query().Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == id && !r.IsDeleted)
            ?? throw new SalesDomainException("The return was not found.");

        public async Task<IReadOnlyList<StockWarehouseDto>> ListWarehousesAsync() =>
            _stock is null ? Array.Empty<StockWarehouseDto>() : await _stock.ListWarehousesAsync();

        public async Task<List<CreditListItemDto>> ListAsync(string? term, CreditStatus? status)
        {
            var q = _uow.SalesReturns.Query().AsNoTracking().Include(r => r.Lines).Where(r => !r.IsDeleted);
            if (status is CreditStatus st) q = q.Where(r => r.Status == st);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                var customers = _uow.Customers.Query().Where(c => c.Name.Contains(t) || c.Code.Contains(t)).Select(c => c.Id);
                var invoices = _uow.SalesInvoices.Query().Where(i => i.Number.Contains(t)).Select(i => i.Id);
                q = q.Where(r => r.Number.Contains(t) || customers.Contains(r.CustomerId) || invoices.Contains(r.SalesInvoiceId));
            }
            var rows = await q.OrderByDescending(r => r.Id).Take(500).ToListAsync();
            var names = await DocumentViews.CustomerNamesAsync(_uow, rows.Select(r => r.CustomerId));
            var ids = rows.Select(r => r.SalesInvoiceId).Distinct().ToList();
            var numbers = await _uow.SalesInvoices.Query().AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Number);
            return rows.Select(r => new CreditListItemDto
            {
                Id = r.Id, Number = r.Number, Date = r.ReturnDate, CustomerName = names.GetValueOrDefault(r.CustomerId)?.Name ?? "",
                SalesInvoiceId = r.SalesInvoiceId, InvoiceNumber = numbers.GetValueOrDefault(r.SalesInvoiceId, ""), Status = CreditApplication.StatusText(r.Status),
                Amount = r.TotalCost
            }).ToList();
        }

        public async Task<CreditDocDto?> GetAsync(int id)
        {
            var r = await _uow.SalesReturns.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (r is null) return null;
            var invoice = await _uow.SalesInvoices.Query().AsNoTracking().Include(i => i.Lines).FirstAsync(i => i.Id == r.SalesInvoiceId);
            var customer = (await DocumentViews.CustomerNamesAsync(_uow, new[] { r.CustomerId })).GetValueOrDefault(r.CustomerId);
            var dto = new CreditDocDto();
            CreditApplication.Header(dto, r, customer, invoice.Number);
            dto.Date = r.ReturnDate; dto.StockDate = r.StockDate; dto.TotalCost = r.TotalCost; dto.CreditNoteId = r.CreditNoteId;
            dto.WarehouseName = (await ListWarehousesAsync()).Where(w => w.Id == r.WarehouseId).Select(w => $"{w.Code} - {w.Name}").FirstOrDefault() ?? "?";
            if (r.CreditNoteId is int cn)
            {
                var note = await _uow.CreditNotes.Query().AsNoTracking().FirstAsync(c => c.Id == cn);
                (dto.CreditNoteNumber, dto.Net, dto.Vat, dto.Total) = (note.Number, note.Net, note.Vat, note.Total);
            }
            dto.Lines = r.Lines.OrderBy(l => l.Id).Select(l =>
            {
                var il = invoice.Lines.First(x => x.Id == l.SalesInvoiceLineId);
                return new CreditLineDto
                {
                    ProductCode = l.ProductCode, ProductName = l.ProductName, UnitCode = l.UnitCode, Kind = il.Kind, Quantity = l.Quantity,
                    UnitPrice = il.UnitPrice, PriceIncludesVat = il.PriceIncludesVat, VatRatePercent = il.VatRatePercent, Cost = l.Cost, Stocked = l.Stocked
                };
            }).ToList();
            return dto;
        }

        /// <summary>The order's warehouse when its goods left from one; else none chosen.</summary>
        private async Task<int> DefaultWarehouseAsync(SalesInvoice invoice)
        {
            var warehouses = await _uow.Deliveries.Query().AsNoTracking()
                .Where(d => d.SalesOrderId == invoice.SalesOrderId && !d.IsDeleted && d.Status == DeliveryStatus.Posted)
                .Select(d => d.WarehouseId).Distinct().ToListAsync();
            return warehouses.Count == 1 ? warehouses[0] : 0;
        }

        public async Task<ReturnEditDto> NewForInvoiceAsync(int invoiceId)
        {
            var invoice = await CreditApplication.LoadInvoiceAsync(_uow, invoiceId);
            if (invoice.Status != SalesInvoiceStatus.Posted) throw new SalesDomainException("Goods can be returned only against a posted invoice.");
            var dto = new ReturnEditDto { SalesInvoiceId = invoice.Id, WarehouseId = await DefaultWarehouseAsync(invoice) };
            dto.Lines = invoice.Lines.Where(l => l.Kind != CatalogItemKind.Service && l.CreditedQuantity < l.Quantity).OrderBy(l => l.Id)
                .Select(l => new CreditLineEditDto { SalesInvoiceLineId = l.Id }).ToList();
            if (dto.Lines.Count == 0) throw new SalesDomainException("No goods on this invoice are left to return.");
            await FillAsync(dto);
            return dto;
        }

        public async Task<ReturnEditDto?> GetForEditAsync(int id)
        {
            var r = await _uow.SalesReturns.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (r is null) return null;
            var invoice = await CreditApplication.LoadInvoiceAsync(_uow, r.SalesInvoiceId);
            var dto = new ReturnEditDto { Id = r.Id, SalesInvoiceId = r.SalesInvoiceId, WarehouseId = r.WarehouseId, ReturnDate = r.ReturnDate, Reason = r.Reason };
            dto.Lines = invoice.Lines.Where(l => l.Kind != CatalogItemKind.Service && (l.CreditedQuantity < l.Quantity || r.Lines.Any(x => x.SalesInvoiceLineId == l.Id)))
                .OrderBy(l => l.Id)
                .Select(l => new CreditLineEditDto { SalesInvoiceLineId = l.Id, Quantity = r.Lines.FirstOrDefault(x => x.SalesInvoiceLineId == l.Id)?.Quantity ?? 0 })
                .ToList();
            await FillAsync(dto);
            return dto;
        }

        public async Task FillAsync(ReturnEditDto dto)
        {
            var invoice = await _uow.SalesInvoices.Query().AsNoTracking().Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == dto.SalesInvoiceId);
            if (invoice is null) return;
            dto.InvoiceNumber = invoice.Number;
            dto.CustomerName = (await DocumentViews.CustomerNamesAsync(_uow, new[] { invoice.CustomerId })).GetValueOrDefault(invoice.CustomerId)?.Name;
            CreditApplication.FillLines(dto.Lines, invoice);
        }

        public async Task<int> SaveAsync(ReturnEditDto dto)
        {
            Require(SalesPermissions.ReturnManage);
            var by = _user.UserName;
            var today = DateTime.Today;
            if ((await Stock.ListWarehousesAsync()).All(w => w.Id != dto.WarehouseId)) throw new SalesDomainException("Choose an active warehouse.");
            var quantities = CreditApplication.Quantities(dto.Lines);
            return await CreditApplication.InTransactionAsync(_uow, async () =>
            {
                SalesReturn r;
                SalesInvoice invoice;
                if (dto.Id == 0)
                {
                    invoice = await CreditApplication.LoadInvoiceAsync(_uow, dto.SalesInvoiceId);
                    r = SalesReturn.Create(await DocumentNumbers.NextAsync(_uow, "SR", "SR", today, by), invoice, dto.WarehouseId, dto.ReturnDate, dto.Reason, today, by);
                    await _uow.SalesReturns.AddAsync(r);
                }
                else
                {
                    r = await LoadAsync(dto.Id);
                    invoice = await CreditApplication.LoadInvoiceAsync(_uow, r.SalesInvoiceId);
                    r.SetHeader(invoice, dto.WarehouseId, dto.ReturnDate, dto.Reason, today, by);
                }
                r.SetLines(invoice, quantities.Select(q => (q.Key, q.Value)), by);
                await _uow.SaveChangesAsync();
                return r.Id;
            });
        }

        public async Task SubmitAsync(int id)
        {
            Require(SalesPermissions.ReturnManage);
            var r = await LoadAsync(id);
            r.Submit(DateTime.UtcNow, _user.UserName);
            await _uow.SaveChangesAsync();
        }

        /// <summary>
        /// The cost per unit each order line's goods left with: their posted deliveries' cost over their quantity. Lines never delivered
        /// through stock come back at nothing and are not stocked.
        /// </summary>
        private async Task<Dictionary<int, (decimal Quantity, decimal Cost, bool Stocked)>> DeliveredCostsAsync(int orderId)
        {
            var deliveries = await _uow.Deliveries.Query().AsNoTracking().Include(d => d.Lines)
                .Where(d => d.SalesOrderId == orderId && !d.IsDeleted && d.Status == DeliveryStatus.Posted).ToListAsync();
            return deliveries.SelectMany(d => d.Lines).GroupBy(l => l.SalesOrderLineId)
                .ToDictionary(g => g.Key, g => (g.Sum(l => l.Quantity), g.Sum(l => l.Cost), g.Any(l => l.Stocked)));
        }

        public async Task ApproveAsync(int id)
        {
            Require(SalesPermissions.ReturnManage);
            var by = _user.UserName;
            var canSelf = _user.HasPermission(SalesPermissions.SelfApprove);
            var stock = Stock;
            await CreditApplication.InTransactionAsync(_uow, async () =>
            {
                var r = await LoadAsync(id);
                var invoice = await CreditApplication.LoadInvoiceAsync(_uow, r.SalesInvoiceId);
                var today = DateTime.Today;
                var now = DateTime.UtcNow;
                r.Approve(by, canSelf, today, now);
                // Checked first: another credit may have taken these quantities since the return was saved.
                var calc = CreditCalculator.Calculate(invoice, r.Lines.ToDictionary(l => l.SalesInvoiceLineId, l => l.Quantity));

                // Back into stock at the cost the goods left with.
                var costs = await DeliveredCostsAsync(invoice.SalesOrderId);
                var back = new List<SaleReturnRequest>();
                foreach (var l in r.Lines.OrderBy(l => l.Id))
                {
                    var il = invoice.Lines.First(x => x.Id == l.SalesInvoiceLineId);
                    var (qty, cost, stocked) = costs.GetValueOrDefault(il.SalesOrderLineId);
                    var lineCost = qty == 0 ? 0 : VatCalculator.Money(cost * l.Quantity / qty);
                    r.SetCost(l.Id, lineCost, stocked);
                    if (stocked) back.Add(new SaleReturnRequest($"SR:{r.Id}:{l.Id}", l.ProductId, r.WarehouseId, l.Quantity, lineCost, r.Id, r.Number));
                }
                if (back.Count > 0) await stock.ReturnFromSaleAsync(back, by);

                // The credit note for the same lines, approved with the return.
                var note = CreditNote.Create(await DocumentNumbers.NextAsync(_uow, "CN", "CN", today, by), invoice, r.ReturnDate, r.Reason, today, r.CreatedBy, r.Id);
                note.SetLines(calc, r.CreatedBy);
                await _uow.CreditNotes.AddAsync(note);
                note.ApproveWithReturn(r, invoice.AccountingPartyId, now);
                CreditApplication.Apply(note, invoice, by);
                await _uow.SaveChangesAsync();
                r.LinkCreditNote(note.Id);
                await _uow.SaveChangesAsync();
                return r.Id;
            });
        }

        public async Task RejectAsync(int id, string reason)
        {
            Require(SalesPermissions.ReturnManage);
            var r = await LoadAsync(id);
            r.Reject(reason, _user.UserName);
            await _uow.SaveChangesAsync();
        }

        public async Task CancelAsync(int id, string reason)
        {
            Require(SalesPermissions.ReturnManage);
            var r = await LoadAsync(id);
            r.Cancel(reason, _user.UserName);
            await _uow.SaveChangesAsync();
        }
    }
}
