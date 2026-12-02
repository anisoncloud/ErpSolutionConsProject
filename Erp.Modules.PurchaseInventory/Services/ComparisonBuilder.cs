using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Enums;

namespace Erp.Modules.PurchaseInventory.Services
{
    public record CompareLineInput(int RfqLineId, string Product, string? UnitCode, decimal Quantity);
    public record CompareCellInput(int RfqLineId, decimal UnitPrice, decimal Quantity);
    public record CompareQuoteInput(
        int QuotationId, int SupplierId, string SupplierName, string? Reference, int PaymentTermsDays, int LeadTimeDays,
        DateTime? ValidUntil, QuotationStatus Status, IReadOnlyList<CompareCellInput> Cells);

    /// <summary>
    /// The side-by-side comparison of quotations. Pure, so it can be tested.
    /// The lowest unit price of a line is marked among quotations that are not expired; the lowest total only among
    /// quotations that cover every line (a partial quotation has a smaller total that cannot be compared) and are not expired.
    /// Rejected quotations are shown but never marked.
    /// </summary>
    public static class ComparisonBuilder
    {
        public static ComparisonDto Build(int rfqId, IReadOnlyList<CompareLineInput> lines, IReadOnlyList<CompareQuoteInput> quotes, DateTime today)
        {
            var result = new ComparisonDto { RfqId = rfqId };

            foreach (var q in quotes)
            {
                var total = q.Cells.Sum(c => Math.Round(c.UnitPrice * c.Quantity, 2, MidpointRounding.AwayFromZero));
                result.Quotations.Add(new ComparisonQuoteDto
                {
                    QuotationId = q.QuotationId, SupplierId = q.SupplierId, SupplierName = q.SupplierName, Reference = q.Reference,
                    Total = total, PaymentTermsDays = q.PaymentTermsDays, LeadTimeDays = q.LeadTimeDays, ValidUntil = q.ValidUntil,
                    IsExpired = q.ValidUntil is DateTime v && v.Date < today.Date,
                    CoversAllLines = lines.All(l => q.Cells.Any(c => c.RfqLineId == l.RfqLineId)),
                    Status = q.Status
                });
            }

            bool Markable(ComparisonQuoteDto q) => !q.IsExpired && q.Status != QuotationStatus.Rejected;

            var eligible = result.Quotations.Where(q => Markable(q) && q.CoversAllLines).ToList();
            if (eligible.Count > 0)
            {
                var min = eligible.Min(q => q.Total);
                foreach (var q in eligible.Where(q => q.Total == min)) q.IsLowestTotal = true;
            }

            foreach (var l in lines)
            {
                var line = new ComparisonLineDto { RfqLineId = l.RfqLineId, Product = l.Product, UnitCode = l.UnitCode, Quantity = l.Quantity };
                foreach (var q in quotes)
                {
                    var cell = q.Cells.FirstOrDefault(c => c.RfqLineId == l.RfqLineId);
                    if (cell is null) continue;
                    line.Cells[q.QuotationId] = new ComparisonCellDto
                    {
                        UnitPrice = cell.UnitPrice, Quantity = cell.Quantity,
                        Total = Math.Round(cell.UnitPrice * cell.Quantity, 2, MidpointRounding.AwayFromZero)
                    };
                }
                var markable = line.Cells.Where(kv => result.Quotations.First(q => q.QuotationId == kv.Key) is var q && Markable(q)).ToList();
                if (markable.Count > 0)
                {
                    var min = markable.Min(kv => kv.Value.UnitPrice);
                    foreach (var kv in markable.Where(kv => kv.Value.UnitPrice == min)) kv.Value.IsLowestPrice = true;
                }
                result.Lines.Add(line);
            }
            return result;
        }
    }
}
