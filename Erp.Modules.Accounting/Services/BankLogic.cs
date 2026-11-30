using System.Globalization;
using Erp.Modules.Accounting.Entities;

namespace Erp.Modules.Accounting.Services
{
    // ---------- statement parsing ----------

    public record ParsedLine(DateTime Date, string? Description, string? Reference, decimal Amount, decimal? Balance);

    public record ParsedStatement(IReadOnlyList<ParsedLine> Lines, decimal? OpeningBalance, decimal? ClosingBalance);

    /// <summary>A statement file format. Add an implementation (and register it) to support another bank's layout or Excel.</summary>
    public interface IBankStatementParser
    {
        string Name { get; }
        bool CanParse(string fileName);
        ParsedStatement Parse(string content);
    }

    /// <summary>
    /// Generic CSV with a header row. Recognised columns (any order, case-insensitive): Date; Description/Narration/Particulars;
    /// Reference/Cheque/Chq no; Debit/Withdrawal and Credit/Deposit (or one signed Amount); optional Balance.
    /// </summary>
    public class CsvBankStatementParser : IBankStatementParser
    {
        private static readonly string[] DateFormats =
            { "yyyy-MM-dd", "dd/MM/yyyy", "dd-MM-yyyy", "dd-MMM-yyyy", "dd MMM yyyy", "d/M/yyyy", "d-M-yyyy", "dd/MM/yy" };

        public string Name => "CSV";
        public bool CanParse(string fileName) => fileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase);

        public ParsedStatement Parse(string content)
        {
            var rows = SimpleCsv.Parse(content.TrimStart('﻿'));
            if (rows.Count < 2) throw new AccountingDomainException("The file needs a header row and at least one line.");

            var header = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
            int Find(params string[] names) => header.FindIndex(h => names.Any(n => h == n || h.StartsWith(n)));
            var date = Find("date", "txn date", "value date", "transaction date");
            var desc = Find("description", "narration", "particulars", "details", "remarks");
            var reference = Find("reference", "cheque", "chq", "check", "ref");
            var debit = Find("debit", "withdrawal", "dr");
            var credit = Find("credit", "deposit", "cr");
            var amount = Find("amount");
            var balance = Find("balance");
            if (date < 0) throw new AccountingDomainException("No Date column found in the header row.");
            if (amount < 0 && (debit < 0 || credit < 0))
                throw new AccountingDomainException("Provide either an Amount column or both Debit/Withdrawal and Credit/Deposit columns.");

            var lines = new List<ParsedLine>();
            var n = 1;
            foreach (var row in rows.Skip(1))
            {
                n++;
                string Cell(int i) => i >= 0 && i < row.Count ? row[i].Trim() : string.Empty;
                try
                {
                    var d = ParseDate(Cell(date));
                    decimal value;
                    if (amount >= 0) value = ParseMoney(Cell(amount)) ?? throw new AccountingDomainException("amount is empty");
                    else
                    {
                        var dr = ParseMoney(Cell(debit)) ?? 0m;
                        var cr = ParseMoney(Cell(credit)) ?? 0m;
                        if (dr != 0 && cr != 0) throw new AccountingDomainException("both debit and credit are filled");
                        value = Math.Abs(cr) - Math.Abs(dr);   // money in is positive
                    }
                    if (value == 0) throw new AccountingDomainException("the amount is zero");
                    lines.Add(new ParsedLine(d, Cell(desc), Cell(reference), value, ParseMoney(Cell(balance))));
                }
                catch (AccountingDomainException ex)
                {
                    throw new AccountingDomainException($"Row {n}: {ex.Message}.");
                }
            }

            // Opening/closing from the running balance column, but only if it is consistent from first row to last.
            decimal? opening = null, closing = null;
            if (balance >= 0 && lines.All(l => l.Balance != null))
            {
                var running = lines[0].Balance!.Value - lines[0].Amount;
                var consistent = true;
                foreach (var l in lines)
                {
                    running += l.Amount;
                    if (running != l.Balance) { consistent = false; break; }
                }
                if (consistent) { opening = lines[0].Balance!.Value - lines[0].Amount; closing = lines[^1].Balance; }
            }
            return new ParsedStatement(lines, opening, closing);
        }

        private static DateTime ParseDate(string text)
        {
            if (DateTime.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d.Date;
            throw new AccountingDomainException($"'{text}' is not a recognised date (use yyyy-MM-dd or dd/MM/yyyy)");
        }

        private static decimal? ParseMoney(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var t = text.Trim().Replace(",", "").Replace(" ", "");
            var negative = t.StartsWith('(') && t.EndsWith(')');
            if (negative) t = t[1..^1];
            if (t.EndsWith("CR", StringComparison.OrdinalIgnoreCase)) t = t[..^2];
            else if (t.EndsWith("DR", StringComparison.OrdinalIgnoreCase)) { t = t[..^2]; negative = !negative; }
            if (!decimal.TryParse(t, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v))
                throw new AccountingDomainException($"'{text}' is not a valid amount");
            return negative ? -v : v;
        }
    }

    // ---------- matching ----------

    public record MatchLine(int Id, DateTime Date, string? Reference, decimal Amount);

    /// <summary>A ledger entry of the bank account. Net is debit minus credit, so money in is positive like a statement line.</summary>
    public record MatchEntry(int Id, DateTime Date, string? Reference, decimal Net);

    public record MatchPair(int LineId, int EntryId);

    public static class BankMatcher
    {
        /// <summary>
        /// One-to-one automatic matching: same amount, dates within the window, and the reference/cheque number when both have one.
        /// A line is matched only when the choice is unambiguous (a reference match, or a single closest candidate) so the engine
        /// never guesses between look-alikes; those are left for manual matching.
        /// </summary>
        public static List<MatchPair> AutoMatch(IEnumerable<MatchLine> lines, IEnumerable<MatchEntry> entries, int windowDays)
        {
            var free = entries.ToList();
            var pairs = new List<MatchPair>();

            foreach (var line in lines.OrderBy(l => l.Date).ThenBy(l => l.Id))
            {
                var candidates = free.Where(e => e.Net == line.Amount && Math.Abs((e.Date.Date - line.Date.Date).Days) <= windowDays).ToList();
                if (candidates.Count == 0) continue;

                MatchEntry? chosen = null;
                var line_ref = Norm(line.Reference);
                if (line_ref != null)
                {
                    var byRef = candidates.Where(e => Norm(e.Reference) == line_ref).ToList();
                    if (byRef.Count > 0) chosen = Closest(byRef, line);
                }
                if (chosen is null)
                {
                    // a reference that disagrees on both sides is evidence of a different transaction
                    var plausible = candidates.Where(e => Norm(e.Reference) == null || line_ref == null).ToList();
                    if (plausible.Count == 1) chosen = plausible[0];
                    else if (plausible.Count > 1) chosen = Closest(plausible, line);
                }
                if (chosen is null) continue;
                pairs.Add(new MatchPair(line.Id, chosen.Id));
                free.Remove(chosen);
            }
            return pairs;
        }

        /// <summary>The nearest-dated candidate, or null if two are equally near.</summary>
        private static MatchEntry? Closest(List<MatchEntry> candidates, MatchLine line)
        {
            var ranked = candidates.Select(e => (e, d: Math.Abs((e.Date.Date - line.Date.Date).Days))).OrderBy(x => x.d).ToList();
            return ranked.Count > 1 && ranked[0].d == ranked[1].d ? null : ranked[0].e;
        }

        private static string? Norm(string? r) => string.IsNullOrWhiteSpace(r) ? null : r.Trim().TrimStart('0').ToUpperInvariant();

        /// <summary>Manual (split/merge) matches are valid when both sides net to the same amount.</summary>
        public static void EnsureBalanced(IReadOnlyCollection<MatchLine> lines, IReadOnlyCollection<MatchEntry> entries)
        {
            if (lines.Count == 0 || entries.Count == 0)
                throw new AccountingDomainException("Select at least one statement line and one ledger entry.");
            var l = lines.Sum(x => x.Amount);
            var e = entries.Sum(x => x.Net);
            if (l != e)
                throw new AccountingDomainException($"The selection does not balance: statement lines {l:N2}, ledger entries {e:N2} (difference {l - e:N2}).");
        }
    }

    // ---------- reconciliation statement ----------

    public static class BankReconciler
    {
        /// <summary>
        /// Builds the reconciliation statement as of a date. Entries and lines count as matched only if their whole match group is
        /// complete by that date, so a cheque that clears after the statement date still shows as outstanding.
        /// </summary>
        public static ReconciliationFigures Compute(decimal statementBalance, decimal glBalance,
            IEnumerable<MatchEntry> unclearedEntries, IEnumerable<MatchLine> unrecordedLines)
        {
            var entries = unclearedEntries.ToList();
            var lines = unrecordedLines.ToList();
            return new ReconciliationFigures(
                statementBalance, glBalance,
                DepositsInTransit: entries.Where(e => e.Net > 0).Sum(e => e.Net),
                OutstandingPayments: -entries.Where(e => e.Net < 0).Sum(e => e.Net),
                UnrecordedDeposits: lines.Where(l => l.Amount > 0).Sum(l => l.Amount),
                UnrecordedWithdrawals: -lines.Where(l => l.Amount < 0).Sum(l => l.Amount));
        }
    }
}
