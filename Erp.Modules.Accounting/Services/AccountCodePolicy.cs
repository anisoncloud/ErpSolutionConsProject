using Erp.Modules.Accounting.Entities;

namespace Erp.Modules.Accounting.Services
{
    /// <summary>Hierarchical numeric code scheme: roots 1..5, children "parent-n" (zero-padded to 3 digits from level 4).</summary>
    public static class AccountCodePolicy
    {
        public static string SuggestNext(Account? parent, IEnumerable<string> siblingCodes)
        {
            var prefix = parent is null ? string.Empty : parent.Code + "-";
            var childLevel = parent is null ? 1 : parent.Level + 1;

            var max = 0;
            foreach (var code in siblingCodes)
            {
                if (!code.StartsWith(prefix, StringComparison.Ordinal)) continue;
                var tail = code[prefix.Length..];
                if (tail.Contains('-')) continue;
                if (int.TryParse(tail, out var n) && n > max) max = n;
            }

            var next = max + 1;
            var segment = childLevel >= 4 ? next.ToString("D3") : next.ToString();
            return prefix + segment;
        }
    }
}
