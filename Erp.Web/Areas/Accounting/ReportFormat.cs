namespace Erp.Web.Areas.Accounting
{
    public static class ReportFormat
    {
        /// <summary>Two decimals, blank for zero (keeps wide tables readable).</summary>
        public static string Money(decimal v) => v == 0 ? "" : v.ToString("N2");

        /// <summary>Signed balance (debit positive) as "1,234.00 Dr" / "50.00 Cr".</summary>
        public static string Balance(decimal v) => v == 0 ? "0.00" : $"{Math.Abs(v):N2} {(v > 0 ? "Dr" : "Cr")}";
    }
}
