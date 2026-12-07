using Erp.Core.Contracts.Inventory;
using Erp.Modules.Sales.Entities;

namespace Erp.Modules.Sales.DTOs
{
    // ---- POS API v1 (JSON). Kept apart from the back-office DTOs: the device and, later, offline sync depend on these shapes.

    public record PosTerminalInfo(int Id, string Code, string Name, int WarehouseId, string ReceiptPrefix);

    public record PosSessionInfo(int Id, string Number, DateTime OpenedAt, decimal OpeningFloat, string OpenedBy);

    /// <summary>What the device needs to start: who is selling, on which terminal, the open session, and the selling rules.</summary>
    public record PosBootstrapDto(
        string ApiVersion, DateTime ServerTimeUtc, string? UserName, string DeviceId,
        PosTerminalInfo? Terminal, PosSessionInfo? Session, int WalkInCustomerId, decimal DiscountLimitPercent, decimal PriceTolerance,
        IReadOnlyList<string> Permissions, IReadOnlyList<PosTerminalInfo> LinkableTerminals,
        /// <summary>The highest receipt number this terminal has sent, so a device can carry on from it.</summary>
        string? LastReceiptNumber, string? ReceiptHeader, string? ReceiptFooter);

    /// <summary>A page of changes: <see cref="NextSince"/> goes into the next call; <see cref="More"/> says whether to call again now.</summary>
    public record PosPage<T>(IReadOnlyList<T> Items, DateTime? NextSince, bool More);

    /// <summary>A product as the till sells it. <see cref="VatCodeId"/> is resolved (the default code when the product has none).</summary>
    public record PosProductDto(int Id, string Code, string Name, string? Barcode, string UnitCode, CatalogItemKind Kind,
        decimal Price, bool PriceIncludesVat, int? VatCodeId, decimal? VatRatePercent, bool IsActive, DateTime ChangedAt);

    public record PosCustomerDto(int Id, Guid ClientId, string Code, string Name, string? Phone, string? Bin, bool IsWalkIn, bool IsActive,
        bool IsProspect, DateTime ChangedAt);

    public record PosVatCodeDto(int Id, string Code, string Name, decimal RatePercent);

    public class PosQuickAddDto
    {
        /// <summary>Made on the device; sending the same one again returns the customer it made.</summary>
        public Guid ClientId { get; set; }
        public string? Name { get; set; }
        public string? Phone { get; set; }
        public string? Bin { get; set; }
        /// <summary>Add even though a customer with this phone exists (after the cashier was shown them).</summary>
        public bool AllowDuplicatePhone { get; set; }
    }

    /// <summary>Either the customer added (or found by client id), or the customers with the same phone to choose from.</summary>
    public record PosQuickAddResult(PosCustomerDto? Customer, IReadOnlyList<PosCustomerDto> SamePhone);

    public class PosOpenSessionDto
    {
        public decimal OpeningFloat { get; set; }
    }

    public class PosCloseSessionDto
    {
        public int SessionId { get; set; }
        public decimal Cash { get; set; }
        public decimal Card { get; set; }
        public decimal MobileWallet { get; set; }
        public string? Notes { get; set; }
    }

    public record PosCountDto(PosPaymentMethod Method, decimal Expected, decimal Counted, decimal Difference);

    /// <summary>A closed session: what was expected and counted per method (shown only after the blind count).</summary>
    public record PosSessionResultDto(int Id, string Number, string Terminal, string Status, DateTime OpenedAt, string OpenedBy, decimal OpeningFloat,
        DateTime? ClosedAt, string? ClosedBy, int Sales, decimal SalesTotal, IReadOnlyList<PosCountDto> Counts, decimal Difference, string? Notes);

    public class PosSaleLineInput
    {
        public int ProductId { get; set; }
        public decimal Quantity { get; set; }
        /// <summary>As charged: the unit price, whether it includes VAT, the discount on the line (same basis), and the VAT code and rate.</summary>
        public decimal UnitPrice { get; set; }
        public bool PriceIncludesVat { get; set; }
        public decimal Discount { get; set; }
        public int VatCodeId { get; set; }
        public decimal VatRatePercent { get; set; }
        /// <summary>The line's figures as the device worked them out; net + VAT must equal the total.</summary>
        public decimal Net { get; set; }
        public decimal Vat { get; set; }
        public decimal Total { get; set; }
    }

    public class PosPaymentInput
    {
        public PosPaymentMethod Method { get; set; }
        public decimal Amount { get; set; }
        public string? Reference { get; set; }
    }

    /// <summary>A complete sale built on the device (rule 1: no server-side cart).</summary>
    public class PosSaleInput
    {
        public Guid ClientSaleId { get; set; }
        public string? ReceiptNumber { get; set; }
        public int SessionId { get; set; }
        /// <summary>The customer by server id, or by the client id of one added on the device; neither means the walk-in customer.</summary>
        public int? CustomerId { get; set; }
        public Guid? CustomerClientId { get; set; }
        /// <summary>The device's time of sale (UTC).</summary>
        public DateTime SoldAt { get; set; }
        public List<PosSaleLineInput> Lines { get; set; } = new();
        public List<PosPaymentInput> Payments { get; set; } = new();
        /// <summary>The device's totals, checked against the lines.</summary>
        public decimal Total { get; set; }
    }

    /// <summary>The recorded sale. <see cref="AlreadyRecorded"/>: the same client sale id was sent before; this is the first result.</summary>
    public record PosSaleResultDto(int Id, Guid ClientSaleId, string Number, string ReceiptNumber, decimal Total, decimal Change, bool NeedsReview,
        bool AlreadyRecorded);

    /// <summary>A sale found by its receipt number, with what each line can still be returned.</summary>
    public record PosReturnableLineDto(int PosSaleLineId, string ProductCode, string ProductName, string UnitCode, decimal Quantity, decimal Returned,
        decimal UnitPrice, bool PriceIncludesVat, decimal Total);

    public record PosReturnableSaleDto(int Id, string Number, string ReceiptNumber, DateTime SoldAt, int CustomerId, string Customer, decimal Total,
        bool OnCredit, decimal CreditLeft, IReadOnlyList<PosReturnableLineDto> Lines);

    public class PosReturnLineInput
    {
        public int PosSaleLineId { get; set; }
        public decimal Quantity { get; set; }
    }

    public class PosReturnInput
    {
        public Guid ClientReturnId { get; set; }
        public int SessionId { get; set; }
        public int PosSaleId { get; set; }
        public PosPaymentMethod RefundMethod { get; set; }
        public string? Reason { get; set; }
        public DateTime ReturnedAt { get; set; }
        public List<PosReturnLineInput> Lines { get; set; } = new();
    }

    public record PosReturnLineDto(string ProductCode, string ProductName, string UnitCode, decimal Quantity, decimal VatRatePercent, decimal Net, decimal Vat,
        decimal Total, decimal Cost, bool Stocked);

    /// <summary>The recorded return (for the slip). <see cref="AlreadyRecorded"/>: the same client return id was sent before.</summary>
    public record PosReturnResultDto(int Id, Guid ClientReturnId, string Number, string SaleNumber, string SaleReceiptNumber, DateTime ReturnedAt,
        string Customer, PosPaymentMethod RefundMethod, decimal Net, decimal Vat, decimal Total, string Reason, IReadOnlyList<PosReturnLineDto> Lines,
        bool AlreadyRecorded);

    public record PosRateDto(decimal RatePercent, decimal Net, decimal Vat);

    public record PosMethodDto(PosPaymentMethod Method, decimal Takings, decimal Refunds, decimal Expected, decimal? Counted, decimal? Difference);

    /// <summary>X report (session open: so far) or Z report (session closed: final, with the count).</summary>
    public record PosSessionReportDto(int Id, string Number, string Terminal, string TerminalName, bool IsFinal, DateTime OpenedAt, string OpenedBy,
        DateTime? ClosedAt, string? ClosedBy, DateTime PrintedAt, decimal OpeningFloat, int Sales, decimal SalesTotal, decimal Discounts, int Returns,
        decimal ReturnsTotal, decimal NetTotal, decimal CreditSales, int Flagged, IReadOnlyList<PosRateDto> VatByRate, IReadOnlyList<PosMethodDto> Methods,
        decimal? Difference);

    // ---- back office

    public class PosTerminalEditDto
    {
        public int Id { get; set; }
        public string? Code { get; set; }
        public string? Name { get; set; }
        public int WarehouseId { get; set; }
        public string? ReceiptPrefix { get; set; }
        public bool IsActive { get; set; } = true;
    }

    public record PosTerminalListDto(int Id, string Code, string Name, string Warehouse, string ReceiptPrefix, bool IsActive, string? DeviceId,
        DateTime? DeviceLinkedAt, string? DeviceLinkedBy, string? OpenSession);

    public record PosSessionListDto(int Id, string Number, string Terminal, string Status, DateTime OpenedAt, string OpenedBy, DateTime? ClosedAt,
        decimal Difference);

    public record PosSaleListDto(int Id, string Number, string ReceiptNumber, string Terminal, DateTime SoldAt, string Customer, decimal Total,
        decimal Credit, bool NeedsReview);

    public record PosSaleLineDto(string ProductCode, string ProductName, string UnitCode, decimal Quantity, decimal UnitPrice, bool PriceIncludesVat,
        decimal Discount, decimal VatRatePercent, decimal Net, decimal Vat, decimal Total, decimal Cost, bool Stocked, string? PriceNote);

    public record PosSalePaymentDto(PosPaymentMethod Method, decimal Amount, string? Reference);

    public record PosSaleDto(int Id, Guid ClientSaleId, string Number, string ReceiptNumber, string Terminal, int SessionId, string SessionNumber,
        int CustomerId, string Customer, string? Cashier, DateTime SoldAt, DateTime ReceivedAt, DateTime? StockDate, decimal Net, decimal Vat, decimal Total,
        decimal Change, bool NeedsReview, IReadOnlyList<PosSaleLineDto> Lines, IReadOnlyList<PosSalePaymentDto> Payments,
        string? ReviewNote = null, IReadOnlyList<PosReturnResultDto>? Returns = null);
}
