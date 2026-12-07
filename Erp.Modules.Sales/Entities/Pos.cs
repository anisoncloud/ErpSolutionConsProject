using System.Text.Json.Serialization;
using Erp.Core;

namespace Erp.Modules.Sales.Entities
{
    /// <summary>How a POS sale is paid. Credit is owed by a named customer (never the walk-in customer).</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<PosPaymentMethod>))]
    public enum PosPaymentMethod { Cash = 1, Card = 2, MobileWallet = 3, Credit = 4 }

    /// <summary>
    /// A till (<c>sales.PosTerminal</c>): sells from one warehouse, numbers its receipts with its prefix (<c>T01-000123</c>), and is used
    /// from the one device linked to it (a device id the browser makes once and keeps).
    /// </summary>
    public class PosTerminal : BaseEntity
    {
        private PosTerminal() { }

        public string Code { get; private set; } = string.Empty;
        public string Name { get; private set; } = string.Empty;
        public int WarehouseId { get; private set; }
        public string ReceiptPrefix { get; private set; } = string.Empty;
        public string? DeviceId { get; private set; }
        public DateTime? DeviceLinkedAt { get; private set; }
        public string? DeviceLinkedBy { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

        public static PosTerminal Create(string code, string name, int warehouseId, string prefix, string? by)
        {
            var t = new PosTerminal { CreatedBy = by };
            t.Set(code, name, warehouseId, prefix, true, by);
            return t;
        }

        public void Set(string code, string name, int warehouseId, string prefix, bool active, string? by)
        {
            code = (code ?? "").Trim().ToUpperInvariant();
            name = (name ?? "").Trim();
            prefix = (prefix ?? "").Trim().ToUpperInvariant();
            if (code.Length is 0 or > 20) throw new SalesDomainException("The terminal code is required (up to 20 characters).");
            if (name.Length is 0 or > 100) throw new SalesDomainException("The terminal name is required (up to 100 characters).");
            if (warehouseId <= 0) throw new SalesDomainException("Choose the warehouse the terminal sells from.");
            if (prefix.Length is 0 or > 10 || !prefix.All(char.IsLetterOrDigit))
                throw new SalesDomainException("The receipt prefix is required: up to 10 letters and digits (e.g. T01).");
            (Code, Name, WarehouseId, ReceiptPrefix, IsActive) = (code, name, warehouseId, prefix, active);
            Touch(by);
        }

        public void LinkDevice(string deviceId, string? by)
        {
            deviceId = DeviceIds.Check(deviceId);
            DeviceId = deviceId;
            DeviceLinkedAt = DateTime.UtcNow;
            DeviceLinkedBy = by;
            Touch(by);
        }

        public void UnlinkDevice(string? by)
        {
            DeviceId = null;
            DeviceLinkedAt = null;
            DeviceLinkedBy = null;
            Touch(by);
        }

        /// <summary>A receipt number this terminal could have given: its prefix, a dash, then digits.</summary>
        public bool OwnsReceiptNumber(string receiptNumber) =>
            receiptNumber.StartsWith(ReceiptPrefix + "-", StringComparison.OrdinalIgnoreCase)
            && receiptNumber.Length > ReceiptPrefix.Length + 1 && receiptNumber[(ReceiptPrefix.Length + 1)..].All(char.IsDigit);

        private void Touch(string? by)
        {
            UpdatedBy = by;
            UpdatedAt = DateTime.UtcNow;
        }
    }

    public static class DeviceIds
    {
        /// <summary>A device id as the browser makes it: 8 to 64 letters, digits or dashes.</summary>
        public static string Check(string? deviceId)
        {
            var d = (deviceId ?? "").Trim();
            if (d.Length is < 8 or > 64 || !d.All(c => char.IsLetterOrDigit(c) || c == '-'))
                throw new SalesDomainException("This device has no valid device id. Reload the POS page.");
            return d;
        }
    }

    public enum PosSessionStatus { Open = 1, Closed = 2 }

    /// <summary>What was counted for one payment method when a session closed, against what the sales say should be there.</summary>
    public class PosSessionCount : BaseEntity
    {
        public int PosSessionId { get; set; }
        public PosPaymentMethod Method { get; set; }
        public decimal Expected { get; set; }
        public decimal Counted { get; set; }
        public decimal Difference { get; set; }
    }

    /// <summary>
    /// A cashier's shift on one terminal (<c>sales.PosSession</c>): opened with a cash float, closed with a blind count per payment method.
    /// One open session per terminal.
    /// </summary>
    public class PosSession : BaseEntity
    {
        private readonly List<PosSessionCount> _counts = new();

        private PosSession() { }

        public string Number { get; private set; } = string.Empty;
        public int PosTerminalId { get; private set; }
        public PosSessionStatus Status { get; private set; } = PosSessionStatus.Open;
        public DateTime OpenedAt { get; private set; }
        public decimal OpeningFloat { get; private set; }
        public DateTime? ClosedAt { get; private set; }
        public string? ClosedBy { get; private set; }
        public string? CloseNotes { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();
        public IReadOnlyCollection<PosSessionCount> Counts => _counts;
        public decimal Difference => _counts.Sum(c => c.Difference);

        public static PosSession Open(string number, PosTerminal terminal, decimal openingFloat, DateTime now, string? by)
        {
            if (!terminal.IsActive) throw new SalesDomainException($"Terminal {terminal.Code} is inactive.");
            if (openingFloat < 0) throw new SalesDomainException("The cash float cannot be negative.");
            if (decimal.Round(openingFloat, 2) != openingFloat) throw new SalesDomainException("The cash float can have at most 2 decimals.");
            return new PosSession { Number = number, PosTerminalId = terminal.Id, OpenedAt = now, OpeningFloat = openingFloat, CreatedBy = by };
        }

        /// <summary>Closes with what was counted per method; <paramref name="expected"/> is what the sales and float say should be there.</summary>
        public void Close(IReadOnlyDictionary<PosPaymentMethod, decimal> expected, IReadOnlyDictionary<PosPaymentMethod, decimal> counted, string? notes,
            DateTime now, string? by)
        {
            if (Status != PosSessionStatus.Open) throw new SalesDomainException("This session is already closed.");
            if (counted.Keys.Contains(PosPaymentMethod.Credit)) throw new SalesDomainException("Credit sales are not counted.");
            foreach (var (m, amount) in counted)
            {
                if (amount < 0) throw new SalesDomainException("A counted amount cannot be negative.");
                if (decimal.Round(amount, 2) != amount) throw new SalesDomainException("A counted amount can have at most 2 decimals.");
            }
            if ((notes ?? "").Trim().Length > 500) throw new SalesDomainException("The notes can be up to 500 characters.");
            _counts.Clear();
            foreach (var m in Enum.GetValues<PosPaymentMethod>().Where(m => m != PosPaymentMethod.Credit))
            {
                var e = expected.GetValueOrDefault(m);
                var c = counted.GetValueOrDefault(m);
                _counts.Add(new PosSessionCount { Method = m, Expected = e, Counted = c, Difference = c - e, CreatedBy = by });
            }
            Status = PosSessionStatus.Closed;
            ClosedAt = now;
            ClosedBy = by;
            CloseNotes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
            UpdatedBy = by;
            UpdatedAt = now;
        }
    }

    /// <summary>A line as sold at the till: price, VAT and discount as charged, the cost it left stock with, and any price difference noted.</summary>
    public class PosSaleLine : SalesLine
    {
        public int PosSaleId { get; set; }
        public decimal Cost { get; set; }
        public bool Stocked { get; set; }
        /// <summary>Set when what was charged differs from the server's price or VAT beyond the tolerance: kept, but flagged for review.</summary>
        public string? PriceNote { get; set; }
    }

    public class PosSalePayment : BaseEntity
    {
        public int PosSaleId { get; set; }
        public PosPaymentMethod Method { get; set; }
        public decimal Amount { get; set; }
        public string? Reference { get; set; }
    }

    /// <summary>
    /// A sale at the till (<c>sales.PosSale</c>): paid (or owed on credit by a named customer) and delivered at once. Built completely on the
    /// device and recorded in one call, idempotent by <see cref="ClientSaleId"/>. Keeps the device's receipt number and sale time, and gets
    /// the server's own number (<c>POS-2026-0001</c>) and receive time. Prices and VAT are stored as charged.
    /// </summary>
    public class PosSale : BaseEntity
    {
        private readonly List<PosSaleLine> _lines = new();
        private readonly List<PosSalePayment> _payments = new();

        private PosSale() { }

        public Guid ClientSaleId { get; private set; }
        public string Number { get; private set; } = string.Empty;
        public string ReceiptNumber { get; private set; } = string.Empty;
        public int PosTerminalId { get; private set; }
        public int PosSessionId { get; private set; }
        public int CustomerId { get; private set; }
        public int? AccountingPartyId { get; private set; }
        public DateTime SoldAt { get; private set; }
        public DateTime ReceivedAt { get; private set; }
        public DateTime? StockDate { get; private set; }
        public decimal Net { get; private set; }
        public decimal Vat { get; private set; }
        public decimal Total { get; private set; }
        public decimal Change { get; private set; }
        public bool NeedsReview { get; private set; }
        public IReadOnlyCollection<PosSaleLine> Lines => _lines;
        public IReadOnlyCollection<PosSalePayment> Payments => _payments;
        public decimal CreditAmount => _payments.Where(p => p.Method == PosPaymentMethod.Credit).Sum(p => p.Amount);
        /// <summary>What a method brought in: the payments less, for cash, the change given back.</summary>
        public decimal Takings(PosPaymentMethod m) => _payments.Where(p => p.Method == m).Sum(p => p.Amount) - (m == PosPaymentMethod.Cash ? Change : 0);

        public static PosSale Create(Guid clientSaleId, string number, string receiptNumber, PosTerminal terminal, PosSession session, Customer customer,
            DateTime soldAt, DateTime receivedAt, string? by)
        {
            if (clientSaleId == Guid.Empty) throw new SalesDomainException("The sale has no client sale id.");
            receiptNumber = (receiptNumber ?? "").Trim().ToUpperInvariant();
            if (!terminal.OwnsReceiptNumber(receiptNumber) || receiptNumber.Length > 30)
                throw new SalesDomainException($"The receipt number must be {terminal.ReceiptPrefix}- followed by digits.");
            if (session.Status != PosSessionStatus.Open || session.PosTerminalId != terminal.Id)
                throw new SalesDomainException("The session is not open on this terminal.");
            if (!customer.IsActive) throw new SalesDomainException($"{customer.Name} is inactive.");
            if (soldAt < session.OpenedAt.AddMinutes(-5) || soldAt > receivedAt.AddMinutes(5))
                throw new SalesDomainException("The sale time is outside the session. Check the device's clock.");
            return new PosSale
            {
                ClientSaleId = clientSaleId, Number = number, ReceiptNumber = receiptNumber, PosTerminalId = terminal.Id, PosSessionId = session.Id,
                CustomerId = customer.Id, SoldAt = soldAt, ReceivedAt = receivedAt, CreatedBy = by
            };
        }

        public void AddLine(PricedLine priced, string? priceNote, string? by)
        {
            var line = new PosSaleLine { PriceNote = priceNote };
            line.Apply(priced, by);
            _lines.Add(line);
            if (priceNote is not null) NeedsReview = true;
        }

        /// <summary>
        /// The payments and the change due. Card, wallet and credit cannot pay more than the sale; cash can (the rest is change). Credit needs a
        /// named customer.
        /// </summary>
        public void SetPayments(IEnumerable<(PosPaymentMethod Method, decimal Amount, string? Reference)> payments, bool walkIn, string? by)
        {
            if (_lines.Count == 0) throw new SalesDomainException("A sale needs at least one line.");
            Net = _lines.Sum(l => l.Net);
            Vat = _lines.Sum(l => l.Vat);
            Total = _lines.Sum(l => l.Total);
            if (Total <= 0) throw new SalesDomainException("The sale total must be greater than zero.");
            _payments.Clear();
            foreach (var (method, amount, reference) in payments)
            {
                if (!Enum.IsDefined(method)) throw new SalesDomainException("A payment has an unknown method.");
                if (amount <= 0) throw new SalesDomainException("Every payment must be greater than zero.");
                if (decimal.Round(amount, 2) != amount) throw new SalesDomainException("A payment can have at most 2 decimals.");
                var r = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim();
                if (r?.Length > 60) throw new SalesDomainException("A payment reference can be up to 60 characters.");
                _payments.Add(new PosSalePayment { Method = method, Amount = amount, Reference = r, CreatedBy = by });
            }
            if (_payments.Count == 0) throw new SalesDomainException("Add a payment.");
            if (walkIn && CreditAmount > 0) throw new SalesDomainException("The walk-in customer can only buy for cash. Choose or add a named customer.");
            var notCash = _payments.Where(p => p.Method != PosPaymentMethod.Cash).Sum(p => p.Amount);
            if (notCash > Total) throw new SalesDomainException("Card, wallet and credit payments cannot be more than the sale total.");
            var paid = _payments.Sum(p => p.Amount);
            if (paid < Total) throw new SalesDomainException($"The payments ({paid:N2}) are less than the total ({Total:N2}).");
            Change = paid - Total;
        }

        public void Promoted(int? accountingPartyId) => AccountingPartyId = accountingPartyId;

        public void SetCost(PosSaleLine line, decimal cost, bool stocked, DateTime date)
        {
            line.Cost = cost;
            line.Stocked = stocked;
            StockDate = date.Date;
        }
    }
}
