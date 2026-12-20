using Erp.Core.Contracts.Inventory;
using Erp.Modules.Construction.Enums;

namespace Erp.Modules.Construction.DTOs
{
    /// <summary>One material bought: how much, for how much, and at which rates.</summary>
    public class MaterialPurchaseSummaryRow
    {
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string? Unit { get; set; }
        public bool IsStocked { get; set; }
        public decimal Quantity { get; set; }
        public decimal Amount { get; set; }
        /// <summary>Amount ÷ quantity (weighted).</summary>
        public decimal AverageRate => Quantity == 0 ? 0 : Math.Round(Amount / Quantity, 2, MidpointRounding.AwayFromZero);
        public decimal MinRate { get; set; }
        public decimal MaxRate { get; set; }
        public decimal Trucks { get; set; }
        public decimal FromSuppliers { get; set; }
        /// <summary>Bought from shops for cash, with no supplier record.</summary>
        public decimal FromShops { get; set; }
        public int Purchases { get; set; }
    }

    public class MaterialPurchaseReport
    {
        public List<MaterialPurchaseSummaryRow> Summary { get; set; } = new();
        public List<MaterialPurchaseLine> Lines { get; set; } = new();
    }

    public class MaterialConsumptionRow
    {
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string? Unit { get; set; }
        public decimal Quantity { get; set; }
        public decimal Value { get; set; }
        /// <summary>Bought for the same projects in the same period, to compare with what was used.</summary>
        public decimal Bought { get; set; }
    }

    public class MaterialConsumptionReport
    {
        public List<MaterialConsumptionRow> Summary { get; set; } = new();
        public List<MaterialIssueLine> Lines { get; set; } = new();
    }

    public class CostLine
    {
        public string Name { get; set; } = string.Empty;
        public decimal Amount { get; set; }
    }

    /// <summary>
    /// What a project has cost: materials used (issued at average cost), items bought that are not stocked, site expenses,
    /// contractor bills and salaries, all posted. Materials still in the site store are not a cost yet.
    /// </summary>
    public class ProjectCostDto
    {
        public int ProjectId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public ProjectStatus Status { get; set; }
        public bool IsActive { get; set; }
        public decimal Budget { get; set; }
        public decimal MaterialConsumed { get; set; }
        public decimal NotStocked { get; set; }
        public decimal SiteExpenses { get; set; }
        public decimal ContractorBills { get; set; }
        public decimal Salaries { get; set; }
        public decimal Total => MaterialConsumed + NotStocked + SiteExpenses + ContractorBills + Salaries;
        /// <summary>Money spent: every material bought (used or still in the store) instead of only what was used.</summary>
        public decimal TotalSpent => MaterialsBought + NotStocked + SiteExpenses + ContractorBills + Salaries;
        public decimal? BudgetUsedPercent => Budget > 0 ? Math.Round(Total * 100 / Budget, 1, MidpointRounding.AwayFromZero) : null;
        public decimal? BudgetLeft => Budget > 0 ? Budget - Total : null;
        /// <summary>Stocked materials bought for the project (into its store or tagged with it).</summary>
        public decimal MaterialsBought { get; set; }
        /// <summary>Value of what is in the site store now.</summary>
        public decimal MaterialsInStore { get; set; }
        /// <summary>Posted bills − posted payments on the project's work orders (negative: advances).</summary>
        public decimal OwedToContractors { get; set; }
        public List<CostLine> ExpensesByHead { get; set; } = new();
    }

    /// <summary>
    /// Everything spent on one project: materials bought (stocked and not), site expenses by head, contractor bills by
    /// contractor and salaries by month. Totals are those of <see cref="Cost"/>, so they match the project cost report.
    /// </summary>
    public class ProjectSpendingReport
    {
        public ProjectCostDto Cost { get; set; } = new();
        public List<MaterialPurchaseSummaryRow> Materials { get; set; } = new();
        public List<CostLine> ContractorBills { get; set; } = new();
        public List<CostLine> Salaries { get; set; } = new();
    }

    public class CostByMonthRow
    {
        public string Name { get; set; } = string.Empty;
        public Dictionary<string, decimal> Months { get; set; } = new();
        public decimal Total => Months.Values.Sum();
        /// <summary>A sub-line (an expense head under "Site expenses").</summary>
        public bool Detail { get; set; }
    }

    public class CostByMonthReport
    {
        /// <summary>yyyy-MM keys, in order.</summary>
        public List<string> Months { get; set; } = new();
        public List<CostByMonthRow> Rows { get; set; } = new();
        public decimal MonthTotal(string month) => Rows.Where(r => !r.Detail).Sum(r => r.Months.GetValueOrDefault(month));
    }
}
