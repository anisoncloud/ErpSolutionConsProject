using Erp.Core.Contracts.Inventory;
using Erp.Modules.Sales.DTOs;
using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Repositories;
using Erp.Modules.Sales.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Sales.Services
{
    /// <summary>
    /// Credit notes (CN-) against a posted invoice, at its prices and VAT: draft, submitted, approved by someone else. Approving recalculates
    /// against the invoice as it is then, counts the credited quantities, and uses the credit against what the invoice still owes; the rest is
    /// the customer's credit, matched to other invoices later. Returns make their own credit notes (<see cref="SalesReturnService"/>).
    /// </summary>
    public interface ICreditNoteService
    {
        Task<List<CreditListItemDto>> ListAsync(string? term, CreditStatus? status);
        Task<CreditDocDto?> GetAsync(int id);
        Task<CreditNoteEditDto> NewForInvoiceAsync(int invoiceId);
        Task<CreditNoteEditDto?> GetForEditAsync(int id);
        Task FillAsync(CreditNoteEditDto dto);
        Task<int> SaveAsync(CreditNoteEditDto dto);
        Task SubmitAsync(int id);
        Task ApproveAsync(int id);
        Task RejectAsync(int id, string reason);
        Task CancelAsync(int id, string reason);
        Task<CreditMatchFormDto> NewMatchAsync(int id);
        Task MatchAsync(int id, IEnumerable<ReceiptMatchDto> matches);
        /// <summary>What an invoice shows: credits used against it, its returns and credit notes, and whether more can be credited.</summary>
        Task FillInvoiceAsync(DocumentViewDto invoice);
    }

    /// <summary>The steps a credit note takes when it is approved, by itself or with its return.</summary>
    internal static class CreditApplication
    {
        public static async Task<SalesInvoice> LoadInvoiceAsync(ISalesUnitOfWork uow, int id) =>
            await uow.SalesInvoices.Query().Include(i => i.Lines).Include(i => i.VatLines).FirstOrDefaultAsync(i => i.Id == id && !i.IsDeleted)
            ?? throw new SalesDomainException("The invoice was not found.");

        /// <summary>Counts the credited quantities on the invoice and uses the credit against what it still owes (on the note's date).</summary>
        public static void Apply(CreditNote note, SalesInvoice invoice, string? by)
        {
            foreach (var l in note.Lines)
            {
                var il = invoice.Lines.First(x => x.Id == l.SalesInvoiceLineId);
                if (il.CreditedQuantity + l.Quantity > il.Quantity)
                    throw new SalesDomainException($"Only {il.Quantity - il.CreditedQuantity:0.####} of {il.ProductCode} is invoiced and not credited yet.");
                il.CreditedQuantity += l.Quantity;
            }
            var amount = Math.Min(note.Total, invoice.Unpaid);
            if (amount > 0)
            {
                note.Allocate(invoice.Id, amount, note.NoteDate, by);
                invoice.ApplyPayment(note.CustomerId, amount, by);
            }
        }

        public static Dictionary<int, decimal> Quantities(IEnumerable<CreditLineEditDto> lines)
        {
            var list = lines.Where(l => l.Quantity != 0).ToList();
            if (list.Select(l => l.SalesInvoiceLineId).Distinct().Count() != list.Count) throw new SalesDomainException("An invoice line can appear only once.");
            return list.ToDictionary(l => l.SalesInvoiceLineId, l => l.Quantity);
        }

        /// <summary>The display fields of a form's lines, from the invoice.</summary>
        public static void FillLines(IEnumerable<CreditLineEditDto> lines, SalesInvoice invoice)
        {
            foreach (var l in lines)
            {
                var il = invoice.Lines.FirstOrDefault(x => x.Id == l.SalesInvoiceLineId);
                if (il is null) continue;
                l.ProductCode = il.ProductCode; l.ProductName = il.ProductName; l.UnitCode = il.UnitCode; l.Kind = il.Kind; l.UnitPrice = il.UnitPrice;
                l.Invoiced = il.Quantity; l.Credited = il.CreditedQuantity; l.Open = il.Quantity - il.CreditedQuantity;
            }
        }

        public static string StatusText(CreditStatus s) => s.ToString();

        public static List<CreditLineDto> Lines(IEnumerable<SalesLine> lines) => lines.OrderBy(l => l.Id).Select(l => new CreditLineDto
        {
            ProductCode = l.ProductCode, ProductName = l.ProductName, UnitCode = l.UnitCode, Kind = l.Kind, Quantity = l.Quantity, UnitPrice = l.UnitPrice,
            PriceIncludesVat = l.PriceIncludesVat, Discount = l.Discount, VatRatePercent = l.VatRatePercent, Net = l.Net, Vat = l.Vat, Total = l.Total
        }).ToList();

        public static void Header(CreditDocDto dto, CreditDocument d, Customer? customer, string invoiceNumber)
        {
            dto.Id = d.Id; dto.Number = d.Number; dto.Status = StatusText(d.Status); dto.CustomerId = d.CustomerId; dto.CustomerName = customer?.Name ?? "";
            dto.SalesInvoiceId = d.SalesInvoiceId; dto.InvoiceNumber = invoiceNumber; dto.Reason = d.Reason; dto.CreatedBy = d.CreatedBy;
            dto.SubmittedAt = d.SubmittedAt; dto.ApprovedBy = d.ApprovedBy; dto.ApprovedAt = d.ApprovedAt; dto.RejectionReason = d.RejectionReason;
            dto.CancelReason = d.CancelReason;
        }

        public static async Task<T> InTransactionAsync<T>(ISalesUnitOfWork uow, Func<Task<T>> work)
        {
            try
            {
                return await uow.ExecuteInTransactionAsync(work);
            }
            catch (StockRejectedException ex) { throw new SalesDomainException(ex.Message); }
            catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException?.Message.Contains("IX_", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new SalesDomainException("Someone else changed this document or its invoice at the same moment. Please try again.");
            }
        }
    }

    public class CreditNoteService : ICreditNoteService
    {
        private readonly ISalesUnitOfWork _uow;
        private readonly ISalesUserContext _user;

        public CreditNoteService(ISalesUnitOfWork uow, ISalesUserContext user)
        {
            _uow = uow;
            _user = user;
        }

        private void Require(string permission)
        {
            if (!_user.HasPermission(permission)) throw new SalesDomainException("You do not have permission to do this.");
        }

        private async Task<CreditNote> LoadAsync(int id) =>
            await _uow.CreditNotes.Query().Include(c => c.Lines).Include(c => c.VatLines).Include(c => c.Allocations)
                .FirstOrDefaultAsync(c => c.Id == id && !c.IsDeleted)
            ?? throw new SalesDomainException("The credit note was not found.");

        public async Task<List<CreditListItemDto>> ListAsync(string? term, CreditStatus? status)
        {
            var q = _uow.CreditNotes.Query().AsNoTracking().Include(c => c.Allocations).Where(c => !c.IsDeleted);
            if (status is CreditStatus st) q = q.Where(c => c.Status == st);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                var customers = _uow.Customers.Query().Where(c => c.Name.Contains(t) || c.Code.Contains(t)).Select(c => c.Id);
                var invoices = _uow.SalesInvoices.Query().Where(i => i.Number.Contains(t)).Select(i => i.Id);
                q = q.Where(c => c.Number.Contains(t) || customers.Contains(c.CustomerId) || invoices.Contains(c.SalesInvoiceId));
            }
            var rows = await q.OrderByDescending(c => c.Id).Take(500).ToListAsync();
            var names = await DocumentViews.CustomerNamesAsync(_uow, rows.Select(r => r.CustomerId));
            var ids = rows.Select(r => r.SalesInvoiceId).Distinct().ToList();
            var numbers = await _uow.SalesInvoices.Query().AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Number);
            return rows.Select(c => new CreditListItemDto
            {
                Id = c.Id, Number = c.Number, Date = c.NoteDate, CustomerName = names.GetValueOrDefault(c.CustomerId)?.Name ?? "",
                SalesInvoiceId = c.SalesInvoiceId, InvoiceNumber = numbers.GetValueOrDefault(c.SalesInvoiceId, ""), Status = CreditApplication.StatusText(c.Status),
                Amount = c.Total, Unallocated = c.Unallocated
            }).ToList();
        }

        public async Task<CreditDocDto?> GetAsync(int id)
        {
            var c = await _uow.CreditNotes.Query().AsNoTracking().Include(x => x.Lines).Include(x => x.VatLines).Include(x => x.Allocations)
                .FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (c is null) return null;
            var customer = (await DocumentViews.CustomerNamesAsync(_uow, new[] { c.CustomerId })).GetValueOrDefault(c.CustomerId);
            var ids = c.Allocations.Select(a => a.SalesInvoiceId).Append(c.SalesInvoiceId).Distinct().ToList();
            var numbers = await _uow.SalesInvoices.Query().AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Number);
            var dto = new CreditDocDto();
            CreditApplication.Header(dto, c, customer, numbers.GetValueOrDefault(c.SalesInvoiceId, ""));
            dto.Date = c.NoteDate; dto.Net = c.Net; dto.Vat = c.Vat; dto.Total = c.Total; dto.Unallocated = c.Unallocated;
            dto.Lines = CreditApplication.Lines(c.Lines);
            dto.VatByCode = c.VatLines.OrderBy(v => v.RatePercent).Select(v => new CreditVatDto(v.RatePercent, v.Base, v.Amount)).ToList();
            dto.Uses = c.Allocations.OrderBy(a => a.Id).Select(a => new CreditUseDto(a.SalesInvoiceId, numbers.GetValueOrDefault(a.SalesInvoiceId, "?"), a.Amount, a.AppliedOn)).ToList();
            if (c.SalesReturnId is int rid)
            {
                dto.SalesReturnId = rid;
                dto.SalesReturnNumber = await _uow.SalesReturns.Query().AsNoTracking().Where(r => r.Id == rid).Select(r => r.Number).FirstOrDefaultAsync();
            }
            dto.CustomerHasUnpaid = await _uow.SalesInvoices.Query().AnyAsync(i =>
                i.CustomerId == c.CustomerId && !i.IsDeleted && i.Status == SalesInvoiceStatus.Posted && i.PaidAmount < i.Total);
            return dto;
        }

        public async Task<CreditNoteEditDto> NewForInvoiceAsync(int invoiceId)
        {
            var invoice = await CreditApplication.LoadInvoiceAsync(_uow, invoiceId);
            if (invoice.Status != SalesInvoiceStatus.Posted) throw new SalesDomainException("A credit note can be made only against a posted invoice.");
            var dto = new CreditNoteEditDto { SalesInvoiceId = invoice.Id };
            dto.Lines = invoice.Lines.Where(l => l.CreditedQuantity < l.Quantity).OrderBy(l => l.Id)
                .Select(l => new CreditLineEditDto { SalesInvoiceLineId = l.Id }).ToList();
            if (dto.Lines.Count == 0) throw new SalesDomainException("Everything on this invoice is already credited.");
            await FillAsync(dto);
            return dto;
        }

        public async Task<CreditNoteEditDto?> GetForEditAsync(int id)
        {
            var c = await _uow.CreditNotes.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (c is null) return null;
            var invoice = await CreditApplication.LoadInvoiceAsync(_uow, c.SalesInvoiceId);
            var dto = new CreditNoteEditDto { Id = c.Id, SalesInvoiceId = c.SalesInvoiceId, NoteDate = c.NoteDate, Reason = c.Reason };
            dto.Lines = invoice.Lines.Where(l => l.CreditedQuantity < l.Quantity || c.Lines.Any(x => x.SalesInvoiceLineId == l.Id)).OrderBy(l => l.Id)
                .Select(l => new CreditLineEditDto { SalesInvoiceLineId = l.Id, Quantity = c.Lines.FirstOrDefault(x => x.SalesInvoiceLineId == l.Id)?.Quantity ?? 0 })
                .ToList();
            await FillAsync(dto);
            return dto;
        }

        public async Task FillAsync(CreditNoteEditDto dto)
        {
            var invoice = await _uow.SalesInvoices.Query().AsNoTracking().Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == dto.SalesInvoiceId);
            if (invoice is null) return;
            dto.InvoiceNumber = invoice.Number;
            dto.CustomerName = (await DocumentViews.CustomerNamesAsync(_uow, new[] { invoice.CustomerId })).GetValueOrDefault(invoice.CustomerId)?.Name;
            CreditApplication.FillLines(dto.Lines, invoice);
        }

        public async Task<int> SaveAsync(CreditNoteEditDto dto)
        {
            Require(SalesPermissions.ReturnManage);
            var by = _user.UserName;
            var today = DateTime.Today;
            var quantities = CreditApplication.Quantities(dto.Lines);
            return await CreditApplication.InTransactionAsync(_uow, async () =>
            {
                CreditNote c;
                SalesInvoice invoice;
                if (dto.Id == 0)
                {
                    invoice = await CreditApplication.LoadInvoiceAsync(_uow, dto.SalesInvoiceId);
                    c = CreditNote.Create(await DocumentNumbers.NextAsync(_uow, "CN", "CN", today, by), invoice, dto.NoteDate, dto.Reason, today, by);
                    await _uow.CreditNotes.AddAsync(c);
                }
                else
                {
                    c = await LoadAsync(dto.Id);
                    invoice = await CreditApplication.LoadInvoiceAsync(_uow, c.SalesInvoiceId);
                    c.SetHeader(invoice, dto.NoteDate, dto.Reason, today, by);
                }
                c.SetLines(CreditCalculator.Calculate(invoice, quantities), by);
                await _uow.SaveChangesAsync();
                return c.Id;
            });
        }

        public async Task SubmitAsync(int id)
        {
            Require(SalesPermissions.ReturnManage);
            var c = await LoadAsync(id);
            if (c.SalesReturnId is not null) throw new SalesDomainException("A credit note made by a return is approved with the return.");
            c.Submit(DateTime.UtcNow, _user.UserName);
            await _uow.SaveChangesAsync();
        }

        public async Task ApproveAsync(int id)
        {
            Require(SalesPermissions.ReturnManage);
            var by = _user.UserName;
            var canSelf = _user.HasPermission(SalesPermissions.SelfApprove);
            await CreditApplication.InTransactionAsync(_uow, async () =>
            {
                var c = await LoadAsync(id);
                var invoice = await CreditApplication.LoadInvoiceAsync(_uow, c.SalesInvoiceId);
                // Worked out again against the invoice as it is now (another credit may have been approved since this one was saved).
                c.SetLines(CreditCalculator.Calculate(invoice, c.Lines.ToDictionary(l => l.SalesInvoiceLineId, l => l.Quantity)), c.UpdatedBy, force: true);
                c.Approve(by, canSelf, invoice.AccountingPartyId, DateTime.UtcNow);
                CreditApplication.Apply(c, invoice, by);
                await _uow.SaveChangesAsync();
                return c.Id;
            });
        }

        public async Task RejectAsync(int id, string reason)
        {
            Require(SalesPermissions.ReturnManage);
            var c = await LoadAsync(id);
            c.Reject(reason, _user.UserName);
            await _uow.SaveChangesAsync();
        }

        public async Task CancelAsync(int id, string reason)
        {
            Require(SalesPermissions.ReturnManage);
            var c = await LoadAsync(id);
            if (c.SalesReturnId is not null) throw new SalesDomainException("A credit note made by a return is cancelled with the return.");
            c.Cancel(reason, _user.UserName);
            await _uow.SaveChangesAsync();
        }

        private async Task<List<SalesInvoice>> UnpaidAsync(int customerId) =>
            (await _uow.SalesInvoices.Query().AsNoTracking()
                .Where(i => i.CustomerId == customerId && !i.IsDeleted && i.Status == SalesInvoiceStatus.Posted && i.PaidAmount < i.Total).ToListAsync())
            .OrderBy(i => i.DueDate).ThenBy(i => i.Id).ToList();

        public async Task<CreditMatchFormDto> NewMatchAsync(int id)
        {
            var c = await LoadAsync(id);
            if (c.Unallocated <= 0) throw new SalesDomainException("This credit note has no credit left to use.");
            var unpaid = await UnpaidAsync(c.CustomerId);
            if (unpaid.Count == 0) throw new SalesDomainException("The customer has no unpaid posted invoices.");
            var left = c.Unallocated;
            var rows = unpaid.Select(i =>
            {
                var amount = Math.Min(left, i.Unpaid);
                left -= amount;
                return new ReceiptMatchDto
                {
                    InvoiceId = i.Id, InvoiceNumber = i.Number, InvoiceDate = i.DocumentDate, DueDate = i.DueDate, Total = i.Total, Unpaid = i.Unpaid, Amount = amount
                };
            }).ToList();
            return new CreditMatchFormDto
            {
                CreditNoteId = c.Id, Number = c.Number, Unallocated = c.Unallocated, Matches = rows,
                CustomerName = (await DocumentViews.CustomerNamesAsync(_uow, new[] { c.CustomerId })).GetValueOrDefault(c.CustomerId)?.Name
            };
        }

        public async Task MatchAsync(int id, IEnumerable<ReceiptMatchDto> matches)
        {
            Require(SalesPermissions.ReturnManage);
            var by = _user.UserName;
            var list = matches.Where(m => m.Amount != 0).ToList();
            if (list.Count == 0) throw new SalesDomainException("Enter an amount for at least one invoice.");
            if (list.Select(m => m.InvoiceId).Distinct().Count() != list.Count) throw new SalesDomainException("An invoice appears more than once.");
            await CreditApplication.InTransactionAsync(_uow, async () =>
            {
                var c = await LoadAsync(id);
                var ids = list.Select(m => m.InvoiceId).ToList();
                var invoices = await _uow.SalesInvoices.Query().Where(i => ids.Contains(i.Id) && !i.IsDeleted).ToDictionaryAsync(i => i.Id);
                foreach (var m in list)
                {
                    var invoice = invoices.GetValueOrDefault(m.InvoiceId) ?? throw new SalesDomainException("A matched invoice was not found.");
                    c.Allocate(invoice.Id, m.Amount, DateTime.Today, by);
                    invoice.ApplyPayment(c.CustomerId, m.Amount, by);
                }
                await _uow.SaveChangesAsync();
                return c.Id;
            });
        }

        public async Task FillInvoiceAsync(DocumentViewDto invoice)
        {
            var id = invoice.Id;
            var notes = await _uow.CreditNotes.Query().AsNoTracking().Include(c => c.Allocations)
                .Where(c => !c.IsDeleted && (c.SalesInvoiceId == id || c.Allocations.Any(a => a.SalesInvoiceId == id))).ToListAsync();
            invoice.Credits = notes.SelectMany(c => c.Allocations.Where(a => a.SalesInvoiceId == id).Select(a => new CreditUseDto(c.Id, c.Number, a.Amount, a.AppliedOn)))
                .OrderBy(x => x.AppliedOn).ToList();
            var returns = await _uow.SalesReturns.Query().AsNoTracking().Include(r => r.Lines).Where(r => r.SalesInvoiceId == id && !r.IsDeleted).ToListAsync();
            invoice.CreditDocuments = returns.Select(r => new CreditRefDto(r.Id, r.Number, "Return", r.ReturnDate, CreditApplication.StatusText(r.Status), r.TotalCost))
                .Concat(notes.Where(c => c.SalesInvoiceId == id).Select(c => new CreditRefDto(c.Id, c.Number, "Credit note", c.NoteDate, CreditApplication.StatusText(c.Status), c.Total)))
                .OrderBy(x => x.Date).ThenBy(x => x.Number).ToList();
            var lines = await _uow.SalesInvoices.Query().AsNoTracking().Where(i => i.Id == id).SelectMany(i => i.Lines).ToListAsync();
            invoice.CanCredit = invoice.Status == "Posted" && lines.Any(l => l.CreditedQuantity < l.Quantity);
            invoice.HasGoodsToReturn = invoice.Status == "Posted" && lines.Any(l => l.Kind != CatalogItemKind.Service && l.CreditedQuantity < l.Quantity);
        }
    }
}
