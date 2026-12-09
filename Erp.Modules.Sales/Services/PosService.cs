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
    /// What the till calls (POS API v1). Every call names the device; the device is linked to one terminal by a manager. The device builds each
    /// sale completely and sends it once (idempotent by its client sale id); prices and VAT are kept as charged, and differences from the
    /// server's price beyond the tolerance are flagged for review, not refused.
    /// </summary>
    public interface IPosApiService
    {
        Task<PosBootstrapDto> BootstrapAsync(string deviceId);
        Task<PosTerminalInfo> LinkDeviceAsync(string deviceId, int terminalId);
        Task<PosPage<PosProductDto>> ProductsAsync(DateTime? changedSince, int take = 500);
        Task<PosPage<PosCustomerDto>> CustomersAsync(DateTime? changedSince, int take = 500);
        Task<IReadOnlyList<PosVatCodeDto>> VatCodesAsync();
        Task<PosQuickAddResult> QuickAddCustomerAsync(PosQuickAddDto dto);
        Task<PosSessionInfo> OpenSessionAsync(string deviceId, PosOpenSessionDto dto);
        Task<PosSessionResultDto> CloseSessionAsync(string deviceId, PosCloseSessionDto dto);
        Task<PosSaleResultDto> SubmitSaleAsync(string deviceId, PosSaleInput sale);
        /// <summary>A sale by its receipt number (any terminal), to take goods back against.</summary>
        Task<PosReturnableSaleDto> FindSaleForReturnAsync(string receiptNumber);
        Task<PosReturnResultDto> SubmitReturnAsync(string deviceId, PosReturnInput input);
        Task<PosSessionReportDto?> ReportAsync(int sessionId);
    }

    /// <summary>Back office: terminals and their devices, sessions and POS sales.</summary>
    public interface IPosAdminService
    {
        Task<List<PosTerminalListDto>> ListTerminalsAsync();
        Task<PosTerminalEditDto?> GetTerminalAsync(int id);
        Task<int> SaveTerminalAsync(PosTerminalEditDto dto);
        Task UnlinkDeviceAsync(int terminalId);
        Task<IReadOnlyList<StockWarehouseDto>> ListWarehousesAsync();
        Task<List<PosSessionListDto>> ListSessionsAsync(int? terminalId, PosSessionStatus? status);
        Task<PosSessionResultDto?> GetSessionAsync(int id);
        Task<List<PosSaleListDto>> ListSalesAsync(string? term, int? sessionId, bool reviewOnly);
        Task<PosSaleDto?> GetSaleAsync(int id);
        Task<PosSessionReportDto?> ReportAsync(int sessionId);
    }

    public class PosService : IPosApiService, IPosAdminService
    {
        public const string ApiVersion = "1";
        private const int MaxTake = 1000;

        private readonly ISalesUnitOfWork _uow;
        private readonly ISalesUserContext _user;
        private readonly IProductCatalogQuery? _catalog;
        private readonly ISalesAccountingGateway? _accounting;
        private readonly IStockService? _stock;
        private readonly ISalesCustomerPartyService? _parties;

        public PosService(ISalesUnitOfWork uow, ISalesUserContext user, IProductCatalogQuery? catalog = null, ISalesAccountingGateway? accounting = null,
            IStockService? stock = null, ISalesCustomerPartyService? parties = null)
        {
            _uow = uow;
            _user = user;
            _catalog = catalog;
            _accounting = accounting;
            _stock = stock;
            _parties = parties;
        }

        private IProductCatalogQuery Catalog => _catalog ?? throw new SalesDomainException("The product catalog (Purchase & Inventory) is not available.");
        private IStockService Stock => _stock ?? throw new SalesDomainException("Stock (Purchase & Inventory) is not available.");

        private void Require(string permission)
        {
            if (!_user.HasPermission(permission)) throw new SalesDomainException("You do not have permission to do this.");
        }

        private async Task<PosTerminal?> TerminalOfAsync(string deviceId)
        {
            var id = DeviceIds.Check(deviceId);
            return await _uow.PosTerminals.Query().FirstOrDefaultAsync(t => t.DeviceId == id && !t.IsDeleted);
        }

        private async Task<PosTerminal> RequireTerminalAsync(string deviceId)
        {
            var t = await TerminalOfAsync(deviceId) ?? throw new SalesDomainException("This device is not linked to a terminal. Ask a manager to link it.");
            if (!t.IsActive) throw new SalesDomainException($"Terminal {t.Code} is inactive.");
            return t;
        }

        private static PosTerminalInfo Info(PosTerminal t) => new(t.Id, t.Code, t.Name, t.WarehouseId, t.ReceiptPrefix);
        private static PosSessionInfo Info(PosSession s) => new(s.Id, s.Number, s.OpenedAt, s.OpeningFloat, s.CreatedBy ?? "");

        private Task<PosSession?> OpenSessionOfAsync(int terminalId) =>
            _uow.PosSessions.Query().FirstOrDefaultAsync(s => s.PosTerminalId == terminalId && s.Status == PosSessionStatus.Open && !s.IsDeleted);

        // ---------------------------------------------------------------- API

        public async Task<PosBootstrapDto> BootstrapAsync(string deviceId)
        {
            Require(SalesPermissions.PosSell);
            deviceId = DeviceIds.Check(deviceId);
            var terminal = await TerminalOfAsync(deviceId);
            var session = terminal is null ? null : await OpenSessionOfAsync(terminal.Id);
            var settings = await _uow.SalesSettings.Query().AsNoTracking().FirstOrDefaultAsync();
            var walkIn = await _uow.Customers.Query().AsNoTracking().Where(c => c.IsWalkIn && !c.IsDeleted).Select(c => c.Id).FirstOrDefaultAsync();
            var permissions = SalesPermissions.All.Where(p => p.StartsWith("POS.") && _user.HasPermission(p)).ToList();
            var linkable = terminal is null && _user.HasPermission(SalesPermissions.PosTerminalManage)
                ? (await _uow.PosTerminals.Query().AsNoTracking().Where(t => t.IsActive && !t.IsDeleted).OrderBy(t => t.Code).ToListAsync()).Select(Info).ToList()
                : new List<PosTerminalInfo>();
            var lastReceipt = terminal is null ? null : await _uow.PosSales.Query().AsNoTracking().Where(x => x.PosTerminalId == terminal.Id)
                .OrderByDescending(x => x.ReceiptNumber.Length).ThenByDescending(x => x.ReceiptNumber).Select(x => x.ReceiptNumber).FirstOrDefaultAsync();
            return new PosBootstrapDto(ApiVersion, DateTime.UtcNow, _user.UserName, deviceId,
                terminal is null ? null : Info(terminal), session is null ? null : Info(session), walkIn,
                settings?.DiscountLimitPercent ?? 0, settings?.PosPriceTolerance ?? 0, permissions, linkable,
                lastReceipt, settings?.ReceiptHeader, settings?.ReceiptFooter);
        }

        public async Task<PosTerminalInfo> LinkDeviceAsync(string deviceId, int terminalId)
        {
            Require(SalesPermissions.PosTerminalManage);
            deviceId = DeviceIds.Check(deviceId);
            var by = _user.UserName;
            return await InTransactionAsync(async () =>
            {
                var terminal = await _uow.PosTerminals.Query().FirstOrDefaultAsync(t => t.Id == terminalId && !t.IsDeleted)
                               ?? throw new SalesDomainException("The terminal was not found.");
                if (!terminal.IsActive) throw new SalesDomainException($"Terminal {terminal.Code} is inactive.");
                // A device serves one terminal: moving it frees the terminal it was on.
                foreach (var other in await _uow.PosTerminals.Query().Where(t => t.DeviceId == deviceId && t.Id != terminalId).ToListAsync())
                    other.UnlinkDevice(by);
                await _uow.SaveChangesAsync();
                terminal.LinkDevice(deviceId, by);
                await _uow.SaveChangesAsync();
                return Info(terminal);
            });
        }

        private static int Take(int take) => take is < 1 or > MaxTake ? MaxTake : take;

        public async Task<PosPage<PosProductDto>> ProductsAsync(DateTime? changedSince, int take = 500)
        {
            Require(SalesPermissions.PosSell);
            take = Take(take);
            var items = await Catalog.ListChangedSinceAsync(changedSince, take);
            var settings = await _uow.SalesSettings.Query().AsNoTracking().FirstOrDefaultAsync();
            var rates = (await VatCodesAsync()).ToDictionary(v => v.Id, v => v.RatePercent);
            var rows = items.Select(i =>
            {
                var vat = i.VatCodeId ?? settings?.DefaultVatCodeId;
                return new PosProductDto(i.Id, i.Code, i.Name, i.Barcode, i.UnitCode, i.Kind, i.SellingPrice, i.PriceIncludesVat, vat,
                    vat is int v && rates.TryGetValue(v, out var r) ? r : null, i.IsActive, i.ChangedAt);
            }).ToList();
            return new PosPage<PosProductDto>(rows, rows.Count == 0 ? changedSince : rows.Max(r => r.ChangedAt), rows.Count == take);
        }

        private static DateTime ChangedAt(Customer c) => c.UpdatedAt > c.CreatedAt ? c.UpdatedAt : c.CreatedAt;

        private static PosCustomerDto Dto(Customer c) =>
            new(c.Id, c.ClientId, c.Code, c.Name, c.Phone, c.Bin, c.IsWalkIn, c.IsActive, c.IsProspect, ChangedAt(c));

        public async Task<PosPage<PosCustomerDto>> CustomersAsync(DateTime? changedSince, int take = 500)
        {
            Require(SalesPermissions.PosSell);
            take = Take(take);
            var q = _uow.Customers.Query().AsNoTracking().Where(c => !c.IsDeleted);
            if (changedSince is DateTime since) q = q.Where(c => c.UpdatedAt > since || c.CreatedAt > since);
            var rows = await q.OrderBy(c => c.UpdatedAt > c.CreatedAt ? c.UpdatedAt : c.CreatedAt).ThenBy(c => c.Id).Take(take).ToListAsync();
            var items = rows.Select(Dto).ToList();
            return new PosPage<PosCustomerDto>(items, items.Count == 0 ? changedSince : items.Max(c => c.ChangedAt), items.Count == take);
        }

        public async Task<IReadOnlyList<PosVatCodeDto>> VatCodesAsync()
        {
            if (_accounting is null) return Array.Empty<PosVatCodeDto>();
            return (await _accounting.ListSalesTaxCodesAsync()).Select(t => new PosVatCodeDto(t.Id, t.Code, t.Name, t.RatePercent)).ToList();
        }

        public async Task<PosQuickAddResult> QuickAddCustomerAsync(PosQuickAddDto dto)
        {
            Require(SalesPermissions.PosCustomerCreate);
            if (dto.ClientId == Guid.Empty) throw new SalesDomainException("The customer has no client id.");
            var known = await _uow.Customers.Query().AsNoTracking().FirstOrDefaultAsync(c => c.ClientId == dto.ClientId);
            if (known is not null) return new PosQuickAddResult(Dto(known), Array.Empty<PosCustomerDto>());
            if (string.IsNullOrWhiteSpace(dto.Phone)) throw new SalesDomainException("Enter the customer's phone number.");
            var key = Customer.KeyOf(dto.Phone);
            if (!dto.AllowDuplicatePhone && key is not null)
            {
                var same = await _uow.Customers.Query().AsNoTracking().Where(c => !c.IsDeleted && c.PhoneKey == key).OrderBy(c => c.Name).ToListAsync();
                if (same.Count > 0) return new PosQuickAddResult(null, same.Select(Dto).ToList());
            }
            var by = _user.UserName;
            var id = await InTransactionAsync(async () =>
            {
                string code;
                do code = await DocumentNumbers.NextMasterAsync(_uow, "CUS", "CUS", by);
                while (await _uow.Customers.ExistsAsync(x => x.Code == code && !x.IsDeleted));
                var c = Customer.Create(code, dto.Name ?? "", dto.ClientId, by);
                c.SetDetails(code, dto.Name ?? "", null, dto.Phone, null, null, dto.Bin, 0, 0, "Added at the POS", by);
                await _uow.Customers.AddAsync(c);
                await _uow.SaveChangesAsync();
                return c.Id;
            });
            var added = await _uow.Customers.Query().AsNoTracking().FirstAsync(c => c.Id == id);
            return new PosQuickAddResult(Dto(added), Array.Empty<PosCustomerDto>());
        }

        public async Task<PosSessionInfo> OpenSessionAsync(string deviceId, PosOpenSessionDto dto)
        {
            Require(SalesPermissions.PosSessionManage);
            var by = _user.UserName;
            return await InTransactionAsync(async () =>
            {
                var terminal = await RequireTerminalAsync(deviceId);
                if (await OpenSessionOfAsync(terminal.Id) is { } open)
                    throw new SalesDomainException($"Session {open.Number} is already open on {terminal.Code}. Close it first.");
                var s = PosSession.Open(await DocumentNumbers.NextAsync(_uow, "SES", "SES", DateTime.Today, by), terminal, dto.OpeningFloat, DateTime.UtcNow, by);
                await _uow.PosSessions.AddAsync(s);
                await _uow.SaveChangesAsync();
                return Info(s);
            });
        }

        private static readonly PosPaymentMethod[] DrawerMethods = { PosPaymentMethod.Cash, PosPaymentMethod.Card, PosPaymentMethod.MobileWallet };

        /// <summary>
        /// What should be in the drawer per method: the float plus cash taken (less change), and the card and wallet payments, less what returns
        /// in this session gave back.
        /// </summary>
        private async Task<Dictionary<PosPaymentMethod, decimal>> ExpectedAsync(PosSession s)
        {
            var (sales, returns) = await SessionDocumentsAsync(s.Id);
            var expected = DrawerMethods.ToDictionary(m => m, m => sales.Sum(x => x.Takings(m)) - returns.Where(r => r.RefundMethod == m).Sum(r => r.Total));
            expected[PosPaymentMethod.Cash] += s.OpeningFloat;
            return expected;
        }

        private async Task<(List<PosSale> Sales, List<PosReturn> Returns)> SessionDocumentsAsync(int sessionId)
        {
            var sales = await _uow.PosSales.Query().AsNoTracking().Include(x => x.Lines).Include(x => x.Payments)
                .Where(x => x.PosSessionId == sessionId && !x.IsDeleted).ToListAsync();
            var returns = await _uow.PosReturns.Query().AsNoTracking().Include(x => x.Lines)
                .Where(x => x.PosSessionId == sessionId && !x.IsDeleted).ToListAsync();
            return (sales, returns);
        }

        public async Task<PosSessionResultDto> CloseSessionAsync(string deviceId, PosCloseSessionDto dto)
        {
            Require(SalesPermissions.PosSessionManage);
            var by = _user.UserName;
            var id = await InTransactionAsync(async () =>
            {
                var terminal = await RequireTerminalAsync(deviceId);
                var s = await _uow.PosSessions.Query().Include(x => x.Counts).FirstOrDefaultAsync(x => x.Id == dto.SessionId && !x.IsDeleted)
                        ?? throw new SalesDomainException("The session was not found.");
                if (s.PosTerminalId != terminal.Id) throw new SalesDomainException("This session belongs to another terminal.");
                var counted = new Dictionary<PosPaymentMethod, decimal>
                {
                    [PosPaymentMethod.Cash] = dto.Cash, [PosPaymentMethod.Card] = dto.Card, [PosPaymentMethod.MobileWallet] = dto.MobileWallet
                };
                s.Close(await ExpectedAsync(s), counted, dto.Notes, DateTime.UtcNow, by);
                await _uow.SaveChangesAsync();
                return s.Id;
            });
            return (await GetSessionAsync(id))!;
        }

        public async Task<PosSaleResultDto> SubmitSaleAsync(string deviceId, PosSaleInput input)
        {
            Require(SalesPermissions.PosSell);
            if (input.ClientSaleId == Guid.Empty) throw new SalesDomainException("The sale has no client sale id.");
            if (await ExistingAsync(input.ClientSaleId, deviceId) is { } first) return first;

            var by = _user.UserName;
            var canDiscount = _user.HasPermission(SalesPermissions.PosDiscount);
            var stock = Stock;
            try
            {
                var id = await InTransactionAsync(async () =>
                {
                    var terminal = await RequireTerminalAsync(deviceId);
                    var session = await _uow.PosSessions.Query().FirstOrDefaultAsync(s => s.Id == input.SessionId && !s.IsDeleted)
                                  ?? throw new SalesDomainException("The session was not found.");
                    var customer = await CustomerOfAsync(input);
                    var receipt = (input.ReceiptNumber ?? "").Trim().ToUpperInvariant();
                    if (await _uow.PosSales.ExistsAsync(x => x.PosTerminalId == terminal.Id && x.ReceiptNumber == receipt))
                        throw new SalesDomainException($"Receipt {receipt} was already used on {terminal.Code} for another sale.");

                    var now = DateTime.UtcNow;
                    var sale = PosSale.Create(input.ClientSaleId, await DocumentNumbers.NextAsync(_uow, "POS", "POS", DateTime.Today, by), receipt,
                        terminal, session, customer, DateTime.SpecifyKind(input.SoldAt, DateTimeKind.Utc), now, by);
                    await AddLinesAsync(sale, input.Lines, canDiscount, by);
                    sale.SetPayments(input.Payments.Select(p => (p.Method, p.Amount, p.Reference)), customer.IsWalkIn, by);
                    if (input.Total != sale.Total)
                        throw new SalesDomainException($"The sale total ({input.Total:N2}) is not the sum of its lines ({sale.Total:N2}).");
                    if (sale.CreditAmount > 0)
                    {
                        if (await CreditCheck.CheckAsync(_uow, customer, sale.CreditAmount, "sale") is { } warning) sale.FlagForReview(warning);
                        sale.Promoted(await CustomerPromotion.EnsureAsync(_uow, _parties, customer.Id, by));
                    }
                    await _uow.PosSales.AddAsync(sale);
                    await _uow.SaveChangesAsync();

                    // Out of the terminal's warehouse, dated the server's date (below zero allowed).
                    var lines = sale.Lines.OrderBy(l => l.Id).ToList();
                    var results = await stock.IssueForSaleAsync(
                        lines.Select(l => new SaleIssueRequest($"POS:{sale.Id}:{l.Id}", l.ProductId, terminal.WarehouseId, l.Quantity, sale.Id, sale.Number)).ToList(), by);
                    foreach (var r in results)
                        sale.SetCost(lines.First(l => $"POS:{sale.Id}:{l.Id}" == r.SourceKey), r.Cost, r.Stocked, r.Date);
                    await _uow.SaveChangesAsync();
                    return sale.Id;
                });
                return Result((await _uow.PosSales.Query().AsNoTracking().FirstAsync(x => x.Id == id)), false);
            }
            catch (SalesDomainException)
            {
                // The same sale arrived twice at once and the other call recorded it (the unique client sale id refused this one).
                if (await ExistingAsync(input.ClientSaleId, deviceId) is { } recorded) return recorded;
                throw;
            }
        }

        private static PosSaleResultDto Result(PosSale s, bool again) => new(s.Id, s.ClientSaleId, s.Number, s.ReceiptNumber, s.Total, s.Change, s.NeedsReview, again);

        private async Task<PosSaleResultDto?> ExistingAsync(Guid clientSaleId, string deviceId)
        {
            var s = await _uow.PosSales.Query().AsNoTracking().FirstOrDefaultAsync(x => x.ClientSaleId == clientSaleId);
            if (s is null) return null;
            var terminal = await TerminalOfAsync(deviceId);
            if (terminal?.Id != s.PosTerminalId) throw new SalesDomainException("This sale was recorded from another terminal.");
            return Result(s, true);
        }

        private async Task<Customer> CustomerOfAsync(PosSaleInput input)
        {
            var q = _uow.Customers.Query().Where(c => !c.IsDeleted);
            Customer? c;
            if (input.CustomerId is int id && id > 0) c = await q.FirstOrDefaultAsync(x => x.Id == id);
            else if (input.CustomerClientId is Guid g && g != Guid.Empty) c = await q.FirstOrDefaultAsync(x => x.ClientId == g);
            else c = await q.FirstOrDefaultAsync(x => x.IsWalkIn);
            return c ?? throw new SalesDomainException("The customer was not found. Download customers again.");
        }

        /// <summary>
        /// Checks each line and keeps it as charged. Refused: unknown products, services, bad quantities or discounts, figures that do not add
        /// up, unknown VAT codes, a discount above the limit without <c>POS.Discount</c>. Flagged (kept): a price or VAT different from the
        /// server's beyond the tolerance, or an inactive product.
        /// </summary>
        private async Task AddLinesAsync(PosSale sale, List<PosSaleLineInput> lines, bool canDiscount, string? by)
        {
            if (lines.Count == 0) throw new SalesDomainException("A sale needs at least one line.");
            if (lines.Count > 500) throw new SalesDomainException("A sale can have at most 500 lines.");
            var settings = await _uow.SalesSettings.Query().AsNoTracking().FirstOrDefaultAsync()
                           ?? throw new SalesDomainException("Set up Sales settings first.");
            var items = (await Catalog.GetByIdsAsync(lines.Select(l => l.ProductId).Distinct())).ToDictionary(i => i.Id);
            var codes = (await VatCodesAsync()).ToDictionary(v => v.Id);
            var n = 0;
            foreach (var l in lines)
            {
                n++;
                var item = items.GetValueOrDefault(l.ProductId) ?? throw new SalesDomainException($"Line {n}: the product was not found.");
                if (item.Kind == CatalogItemKind.Service) throw new SalesDomainException($"Line {n}: {item.Name} is a service and is not sold at the POS.");
                if (l.Quantity <= 0 || decimal.Round(l.Quantity, 4) != l.Quantity)
                    throw new SalesDomainException($"Line {n}: the quantity must be greater than zero, with at most 4 decimals.");
                if (l.UnitPrice < 0 || l.Discount < 0) throw new SalesDomainException($"Line {n}: a price or discount cannot be negative.");
                var code = codes.GetValueOrDefault(l.VatCodeId) ?? throw new SalesDomainException($"Line {n}: the VAT code is not an active output VAT code.");

                // The device's own arithmetic must hold: these are the figures stored and posted.
                var own = VatCalculator.Calculate(new[] { new VatLineInput(l.Quantity, l.UnitPrice, l.PriceIncludesVat, l.VatRatePercent, l.Discount) },
                    VatRounding.PerLine).Lines[0];
                if (l.Net + l.Vat != l.Total || Math.Abs(own.Total - l.Total) > 0.01m || Math.Abs(own.Vat - l.Vat) > 0.01m)
                    throw new SalesDomainException($"Line {n} ({item.Code}): net, VAT and total do not match its price, quantity and discount.");
                var gross = VatCalculator.Money(l.Quantity * l.UnitPrice);
                if (gross > 0 && l.Discount * 100 / gross > settings.DiscountLimitPercent && !canDiscount)
                    throw new SalesDomainException($"Line {n} ({item.Code}): a discount above {settings.DiscountLimitPercent:0.##}% needs POS discount permission.");

                var notes = new List<string>();
                if (!item.IsActive) notes.Add("the product is inactive");
                var serverCode = item.VatCodeId ?? settings.DefaultVatCodeId;
                var serverRate = serverCode is int sc && codes.TryGetValue(sc, out var scode) ? scode.RatePercent : (decimal?)null;
                if (serverCode != l.VatCodeId || serverRate != l.VatRatePercent)
                    notes.Add($"VAT {l.VatRatePercent:0.##}% charged, {(serverRate is null ? "no VAT code" : $"{serverRate:0.##}%")} expected");
                else if (code.RatePercent != l.VatRatePercent)
                    notes.Add($"VAT {l.VatRatePercent:0.##}% charged, the code's rate is {code.RatePercent:0.##}%");
                var charged = Gross(l.UnitPrice, l.PriceIncludesVat, l.VatRatePercent);
                var expected = Gross(item.SellingPrice, item.PriceIncludesVat, serverRate ?? l.VatRatePercent);
                if (Math.Abs(charged - expected) * l.Quantity > settings.PosPriceTolerance)
                    notes.Add($"price {charged:N2} charged, {expected:N2} expected (with VAT)");

                sale.AddLine(new PricedLine(item.Id, item.Code, item.Name, item.UnitCode, item.Kind, l.Quantity, l.UnitPrice, l.PriceIncludesVat,
                    l.Discount, l.VatCodeId, l.VatRatePercent, null, l.Net, l.Vat, l.Total), notes.Count == 0 ? null : string.Join("; ", notes), by);
            }
        }

        public async Task<PosReturnableSaleDto> FindSaleForReturnAsync(string receiptNumber)
        {
            Require(SalesPermissions.PosReturn);
            var number = (receiptNumber ?? "").Trim().ToUpperInvariant();
            if (number.Length == 0) throw new SalesDomainException("Enter the receipt number.");
            var s = await _uow.PosSales.Query().AsNoTracking().Include(x => x.Lines).Include(x => x.Payments)
                        .FirstOrDefaultAsync(x => (x.ReceiptNumber == number || x.Number == number) && !x.IsDeleted)
                    ?? throw new SalesDomainException($"No sale has receipt {number}.");
            var customer = (await DocumentViews.CustomerNamesAsync(_uow, new[] { s.CustomerId })).GetValueOrDefault(s.CustomerId)?.Name ?? "";
            return new PosReturnableSaleDto(s.Id, s.Number, s.ReceiptNumber, s.SoldAt, s.CustomerId, customer, s.Total, s.CreditAmount > 0, s.CreditLeft,
                s.Lines.OrderBy(l => l.Id).Select(l => new PosReturnableLineDto(l.Id, l.ProductCode, l.ProductName, l.UnitCode, l.Quantity, l.ReturnedQuantity,
                    l.UnitPrice, l.PriceIncludesVat, l.Total)).ToList());
        }

        public async Task<PosReturnResultDto> SubmitReturnAsync(string deviceId, PosReturnInput input)
        {
            Require(SalesPermissions.PosReturn);
            if (input.ClientReturnId == Guid.Empty) throw new SalesDomainException("The return has no client return id.");
            if (await ExistingReturnAsync(input.ClientReturnId) is { } first) return first;
            var lines = input.Lines.Where(l => l.Quantity != 0).ToList();
            if (lines.Select(l => l.PosSaleLineId).Distinct().Count() != lines.Count) throw new SalesDomainException("A sale line appears more than once.");
            var by = _user.UserName;
            var stock = Stock;
            try
            {
                var id = await InTransactionAsync(async () =>
                {
                    var terminal = await RequireTerminalAsync(deviceId);
                    var session = await _uow.PosSessions.Query().FirstOrDefaultAsync(x => x.Id == input.SessionId && !x.IsDeleted)
                                  ?? throw new SalesDomainException("The session was not found.");
                    var sale = await _uow.PosSales.Query().Include(x => x.Lines).Include(x => x.Payments).FirstOrDefaultAsync(x => x.Id == input.PosSaleId && !x.IsDeleted)
                               ?? throw new SalesDomainException("The sale was not found.");
                    var now = DateTime.UtcNow;
                    var returnedAt = DateTime.SpecifyKind(input.ReturnedAt == default ? now : input.ReturnedAt, DateTimeKind.Utc);
                    var r = PosReturn.Create(input.ClientReturnId, await DocumentNumbers.NextAsync(_uow, "PSR", "PSR", DateTime.Today, by), terminal, session, sale,
                        lines.ToDictionary(l => l.PosSaleLineId, l => l.Quantity), input.RefundMethod, input.Reason, returnedAt, now, by);
                    await _uow.PosReturns.AddAsync(r);
                    await _uow.SaveChangesAsync();

                    // Back into the till's warehouse at the cost the goods left with.
                    var back = r.Lines.Where(l => l.Stocked).OrderBy(l => l.Id)
                        .Select(l => new SaleReturnRequest($"POSR:{r.Id}:{l.Id}", l.ProductId, terminal.WarehouseId, l.Quantity, l.Cost, r.Id, r.Number)).ToList();
                    if (back.Count > 0) await stock.ReturnFromSaleAsync(back, by);
                    r.SetStock(DateTime.Today);
                    await _uow.SaveChangesAsync();
                    return r.Id;
                });
                return (await ExistingReturnAsync(input.ClientReturnId, again: false))!;
            }
            catch (SalesDomainException)
            {
                if (await ExistingReturnAsync(input.ClientReturnId) is { } recorded) return recorded;
                throw;
            }
        }

        private async Task<PosReturnResultDto?> ExistingReturnAsync(Guid clientReturnId, bool again = true)
        {
            var r = await _uow.PosReturns.Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.ClientReturnId == clientReturnId);
            if (r is null) return null;
            var sale = await _uow.PosSales.Query().AsNoTracking().FirstAsync(x => x.Id == r.PosSaleId);
            var customer = (await DocumentViews.CustomerNamesAsync(_uow, new[] { r.CustomerId })).GetValueOrDefault(r.CustomerId)?.Name ?? "";
            return ReturnDto(r, sale, customer, again);
        }

        private static PosReturnResultDto ReturnDto(PosReturn r, PosSale sale, string customer, bool again) =>
            new(r.Id, r.ClientReturnId, r.Number, sale.Number, sale.ReceiptNumber, r.ReturnedAt, customer, r.RefundMethod, r.Net, r.Vat, r.Total, r.Reason,
                r.Lines.OrderBy(l => l.Id).Select(l => new PosReturnLineDto(l.ProductCode, l.ProductName, l.UnitCode, l.Quantity, l.VatRatePercent, l.Net, l.Vat,
                    l.Total, l.Cost, l.Stocked)).ToList(), again);

        public async Task<PosSessionReportDto?> ReportAsync(int sessionId)
        {
            var s = await _uow.PosSessions.Query().AsNoTracking().Include(x => x.Counts).FirstOrDefaultAsync(x => x.Id == sessionId && !x.IsDeleted);
            if (s is null) return null;
            var terminal = await _uow.PosTerminals.Query().AsNoTracking().FirstAsync(t => t.Id == s.PosTerminalId);
            var (sales, returns) = await SessionDocumentsAsync(s.Id);
            var expected = await ExpectedAsync(s);
            var rates = sales.SelectMany(x => x.Lines).Select(l => (l.VatRatePercent, l.Net, l.Vat))
                .Concat(returns.SelectMany(x => x.Lines).Select(l => (l.VatRatePercent, -l.Net, -l.Vat)))
                .GroupBy(x => x.VatRatePercent).OrderBy(g => g.Key).Select(g => new PosRateDto(g.Key, g.Sum(x => x.Item2), g.Sum(x => x.Item3))).ToList();
            var closed = s.Status == PosSessionStatus.Closed;
            var methods = DrawerMethods.Select(m =>
            {
                var count = s.Counts.FirstOrDefault(c => c.Method == m);
                return new PosMethodDto(m, sales.Sum(x => x.Takings(m)), returns.Where(r => r.RefundMethod == m).Sum(r => r.Total),
                    closed && count is not null ? count.Expected : expected[m], count?.Counted, count?.Difference);
            }).ToList();
            var salesTotal = sales.Sum(x => x.Total);
            var returnsTotal = returns.Sum(x => x.Total);
            return new PosSessionReportDto(s.Id, s.Number, terminal.Code, terminal.Name, closed, s.OpenedAt, s.CreatedBy ?? "", s.ClosedAt, s.ClosedBy,
                DateTime.UtcNow, s.OpeningFloat, sales.Count, salesTotal, sales.SelectMany(x => x.Lines).Sum(l => l.Discount), returns.Count, returnsTotal,
                salesTotal - returnsTotal, sales.Sum(x => x.CreditAmount) - returns.Where(r => r.RefundMethod == PosPaymentMethod.Credit).Sum(r => r.Total),
                sales.Count(x => x.NeedsReview), rates, methods, closed ? s.Difference : null);
        }

        private static decimal Gross(decimal price, bool includesVat, decimal rate) => includesVat ? price : VatCalculator.Money(price * (100 + rate) / 100);

        private async Task<T> InTransactionAsync<T>(Func<Task<T>> work)
        {
            try { return await _uow.ExecuteInTransactionAsync(work); }
            catch (StockRejectedException ex) { throw new SalesDomainException(ex.Message); }
            catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException?.Message.Contains("IX_", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new SalesDomainException("Someone else changed this at the same moment. Please try again.");
            }
        }

        // ---------------------------------------------------------------- back office

        public async Task<IReadOnlyList<StockWarehouseDto>> ListWarehousesAsync() =>
            _stock is null ? Array.Empty<StockWarehouseDto>() : await _stock.ListWarehousesAsync();

        public async Task<List<PosTerminalListDto>> ListTerminalsAsync()
        {
            var terminals = await _uow.PosTerminals.Query().AsNoTracking().Where(t => !t.IsDeleted).OrderBy(t => t.Code).ToListAsync();
            var open = await _uow.PosSessions.Query().AsNoTracking().Where(s => s.Status == PosSessionStatus.Open && !s.IsDeleted)
                .ToDictionaryAsync(s => s.PosTerminalId, s => s.Number);
            var warehouses = (await ListWarehousesAsync()).ToDictionary(w => w.Id, w => $"{w.Code} - {w.Name}");
            return terminals.Select(t => new PosTerminalListDto(t.Id, t.Code, t.Name, warehouses.GetValueOrDefault(t.WarehouseId, "?"), t.ReceiptPrefix,
                t.IsActive, t.DeviceId, t.DeviceLinkedAt, t.DeviceLinkedBy, open.GetValueOrDefault(t.Id))).ToList();
        }

        public async Task<PosTerminalEditDto?> GetTerminalAsync(int id)
        {
            var t = await _uow.PosTerminals.Query().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            return t is null ? null : new PosTerminalEditDto { Id = t.Id, Code = t.Code, Name = t.Name, WarehouseId = t.WarehouseId, ReceiptPrefix = t.ReceiptPrefix, IsActive = t.IsActive };
        }

        public async Task<int> SaveTerminalAsync(PosTerminalEditDto dto)
        {
            Require(SalesPermissions.PosTerminalManage);
            var by = _user.UserName;
            if ((await ListWarehousesAsync()).All(w => w.Id != dto.WarehouseId)) throw new SalesDomainException("Choose an active warehouse.");
            return await InTransactionAsync(async () =>
            {
                PosTerminal t;
                if (dto.Id == 0)
                {
                    t = PosTerminal.Create(dto.Code ?? "", dto.Name ?? "", dto.WarehouseId, dto.ReceiptPrefix ?? "", by);
                    await _uow.PosTerminals.AddAsync(t);
                }
                else
                {
                    t = await _uow.PosTerminals.Query().FirstOrDefaultAsync(x => x.Id == dto.Id && !x.IsDeleted) ?? throw new SalesDomainException("The terminal was not found.");
                    var open = await OpenSessionOfAsync(t.Id);
                    if (open is not null && (dto.WarehouseId != t.WarehouseId || !dto.IsActive))
                        throw new SalesDomainException($"Session {open.Number} is open: close it before changing the warehouse or deactivating the terminal.");
                    if (!string.Equals(dto.ReceiptPrefix?.Trim(), t.ReceiptPrefix, StringComparison.OrdinalIgnoreCase)
                        && await _uow.PosSales.ExistsAsync(s => s.PosTerminalId == t.Id))
                        throw new SalesDomainException("The receipt prefix cannot change once the terminal has sold.");
                    t.Set(dto.Code ?? "", dto.Name ?? "", dto.WarehouseId, dto.ReceiptPrefix ?? "", dto.IsActive, by);
                }
                var code = t.Code;
                var prefix = t.ReceiptPrefix;
                var id = t.Id;
                if (await _uow.PosTerminals.ExistsAsync(x => x.Id != id && !x.IsDeleted && (x.Code == code || x.ReceiptPrefix == prefix)))
                    throw new SalesDomainException("Another terminal already has this code or receipt prefix.");
                await _uow.SaveChangesAsync();
                return t.Id;
            });
        }

        public async Task UnlinkDeviceAsync(int terminalId)
        {
            Require(SalesPermissions.PosTerminalManage);
            var t = await _uow.PosTerminals.Query().FirstOrDefaultAsync(x => x.Id == terminalId && !x.IsDeleted) ?? throw new SalesDomainException("The terminal was not found.");
            t.UnlinkDevice(_user.UserName);
            await _uow.SaveChangesAsync();
        }

        private async Task<Dictionary<int, string>> TerminalCodesAsync() =>
            await _uow.PosTerminals.Query().AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Code);

        public async Task<List<PosSessionListDto>> ListSessionsAsync(int? terminalId, PosSessionStatus? status)
        {
            var q = _uow.PosSessions.Query().AsNoTracking().Include(s => s.Counts).Where(s => !s.IsDeleted);
            if (terminalId is int t) q = q.Where(s => s.PosTerminalId == t);
            if (status is PosSessionStatus st) q = q.Where(s => s.Status == st);
            var rows = await q.OrderByDescending(s => s.Id).Take(500).ToListAsync();
            var codes = await TerminalCodesAsync();
            return rows.Select(s => new PosSessionListDto(s.Id, s.Number, codes.GetValueOrDefault(s.PosTerminalId, "?"), s.Status.ToString(), s.OpenedAt,
                s.CreatedBy ?? "", s.ClosedAt, s.Difference)).ToList();
        }

        public async Task<PosSessionResultDto?> GetSessionAsync(int id)
        {
            var s = await _uow.PosSessions.Query().AsNoTracking().Include(x => x.Counts).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (s is null) return null;
            var sales = await _uow.PosSales.Query().AsNoTracking().Where(x => x.PosSessionId == id && !x.IsDeleted).Select(x => x.Total).ToListAsync();
            var codes = await TerminalCodesAsync();
            return new PosSessionResultDto(s.Id, s.Number, codes.GetValueOrDefault(s.PosTerminalId, "?"), s.Status.ToString(), s.OpenedAt, s.CreatedBy ?? "",
                s.OpeningFloat, s.ClosedAt, s.ClosedBy, sales.Count, sales.Sum(),
                s.Counts.OrderBy(c => c.Method).Select(c => new PosCountDto(c.Method, c.Expected, c.Counted, c.Difference)).ToList(), s.Difference, s.CloseNotes);
        }

        public async Task<List<PosSaleListDto>> ListSalesAsync(string? term, int? sessionId, bool reviewOnly)
        {
            var q = _uow.PosSales.Query().AsNoTracking().Include(s => s.Payments).Where(s => !s.IsDeleted);
            if (sessionId is int sid) q = q.Where(s => s.PosSessionId == sid);
            if (reviewOnly) q = q.Where(s => s.NeedsReview);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                var customers = _uow.Customers.Query().Where(c => c.Name.Contains(t) || c.Code.Contains(t) || (c.Phone != null && c.Phone.Contains(t))).Select(c => c.Id);
                q = q.Where(s => s.Number.Contains(t) || s.ReceiptNumber.Contains(t) || customers.Contains(s.CustomerId));
            }
            var rows = await q.OrderByDescending(s => s.Id).Take(500).ToListAsync();
            var names = await DocumentViews.CustomerNamesAsync(_uow, rows.Select(r => r.CustomerId));
            var codes = await TerminalCodesAsync();
            return rows.Select(s => new PosSaleListDto(s.Id, s.Number, s.ReceiptNumber, codes.GetValueOrDefault(s.PosTerminalId, "?"), s.SoldAt,
                names.GetValueOrDefault(s.CustomerId)?.Name ?? "", s.Total, s.CreditAmount, s.NeedsReview)).ToList();
        }

        public async Task<PosSaleDto?> GetSaleAsync(int id)
        {
            var s = await _uow.PosSales.Query().AsNoTracking().Include(x => x.Lines).Include(x => x.Payments).FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (s is null) return null;
            var customer = (await DocumentViews.CustomerNamesAsync(_uow, new[] { s.CustomerId })).GetValueOrDefault(s.CustomerId)?.Name ?? "";
            var session = await _uow.PosSessions.Query().AsNoTracking().Where(x => x.Id == s.PosSessionId).Select(x => x.Number).FirstOrDefaultAsync() ?? "?";
            var codes = await TerminalCodesAsync();
            var returns = await _uow.PosReturns.Query().AsNoTracking().Include(x => x.Lines).Where(x => x.PosSaleId == s.Id && !x.IsDeleted).OrderBy(x => x.Id).ToListAsync();
            return new PosSaleDto(s.Id, s.ClientSaleId, s.Number, s.ReceiptNumber, codes.GetValueOrDefault(s.PosTerminalId, "?"), s.PosSessionId, session,
                s.CustomerId, customer, s.CreatedBy, s.SoldAt, s.ReceivedAt, s.StockDate, s.Net, s.Vat, s.Total, s.Change, s.NeedsReview,
                s.Lines.OrderBy(l => l.Id).Select(l => new PosSaleLineDto(l.ProductCode, l.ProductName, l.UnitCode, l.Quantity, l.UnitPrice, l.PriceIncludesVat,
                    l.Discount, l.VatRatePercent, l.Net, l.Vat, l.Total, l.Cost, l.Stocked, l.PriceNote)).ToList(),
                s.Payments.OrderBy(p => p.Id).Select(p => new PosSalePaymentDto(p.Method, p.Amount, p.Reference)).ToList(),
                s.ReviewNote, returns.Select(r => ReturnDto(r, s, customer, false)).ToList());
        }
    }
}
