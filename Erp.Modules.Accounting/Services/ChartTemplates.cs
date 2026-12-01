using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;

namespace Erp.Modules.Accounting.Services
{
    /// <summary>
    /// A starter chart of accounts for a Bangladesh business. It is a convenience, not advice: rename, add and remove to suit
    /// the company, and have an accountant confirm the tax-related accounts. Codes come from <see cref="AccountCodePolicy"/>.
    /// </summary>
    public static class ChartTemplates
    {
        public const string Bangladesh = "bd-standard";

        private enum Kind { Plain, Cash, Bank, Control }

        private record Node(string Name, Kind Kind = Kind.Plain, params Node[] Children)
        {
            public bool IsGroup => Children.Length > 0;
        }

        private static Node P(string name, Kind kind = Kind.Plain) => new(name, kind);
        private static Node G(string name, params Node[] children) => new(name, Kind.Plain, children);

        private static readonly Dictionary<AccountType, Node[]> Tree = new()
        {
            [AccountType.Asset] = new[]
            {
                G("Non-Current Assets",
                    P("Land and Buildings"), P("Plant and Machinery"), P("Furniture and Fixtures"), P("Office Equipment"), P("Vehicles"),
                    P("Accumulated Depreciation")),
                G("Current Assets",
                    G("Cash and Bank", P("Cash in Hand", Kind.Cash), P("Bank - Current Account", Kind.Bank)),
                    P("Accounts Receivable", Kind.Control),
                    P("Advance Income Tax (AIT)"),
                    P("VAT Receivable (Input VAT)"),
                    P("Advances and Prepayments"),
                    P("Inventory"))
            },
            [AccountType.Liability] = new[]
            {
                G("Current Liabilities",
                    P("Accounts Payable", Kind.Control),
                    P("VAT Payable (Output VAT)"),
                    P("AIT / TDS Payable"),
                    P("VDS Payable"),
                    P("Salaries Payable"),
                    P("Accrued Expenses"),
                    P("Short-term Loans")),
                G("Non-Current Liabilities", P("Long-term Loans"))
            },
            [AccountType.Equity] = new[] { P("Share Capital"), P("Retained Earnings"), P("Reserves") },
            [AccountType.Income] = new[]
            {
                P("Sales Revenue"), P("Service Revenue"), P("Sales Returns and Discounts"), P("Interest Income"), P("Other Income")
            },
            [AccountType.Expense] = new[]
            {
                P("Cost of Goods Sold"), P("Salaries and Wages"), P("Rent"), P("Utilities"), P("Office Supplies"),
                P("Repairs and Maintenance"), P("Travel and Conveyance"), P("Professional Fees"), P("Advertising"),
                P("Depreciation"), P("Bank Charges"), P("Excise Duty"), P("Interest Expense"), P("Miscellaneous Expenses")
            }
        };

        /// <summary>Builds the template accounts under the given roots (one per account type). Nothing is saved.</summary>
        public static List<Account> Build(IReadOnlyDictionary<AccountType, Account> roots)
        {
            var created = new List<Account>();
            foreach (var (type, nodes) in Tree)
            {
                if (!roots.TryGetValue(type, out var root)) throw new AccountingDomainException($"The chart has no {type} root account.");
                Add(root, nodes, created);
            }
            return created;
        }

        public static int AccountCount => Tree.Values.Sum(Count);

        private static int Count(IEnumerable<Node> nodes) => nodes.Sum(n => 1 + Count(n.Children));

        private static void Add(Account parent, IEnumerable<Node> nodes, List<Account> created)
        {
            var siblings = new List<string>();
            foreach (var node in nodes)
            {
                var code = AccountCodePolicy.SuggestNext(parent, siblings);
                siblings.Add(code);
                var account = Account.CreateChild(parent, code, node.Name, node.IsGroup);
                if (!node.IsGroup && node.Kind != Kind.Plain)
                    account.SetFlags(node.Kind == Kind.Bank, node.Kind == Kind.Cash, node.Kind == Kind.Control, null);
                created.Add(account);
                if (node.IsGroup) Add(account, node.Children, created);
            }
        }
    }
}
