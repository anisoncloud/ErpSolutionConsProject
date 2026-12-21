using Erp.Core.Contracts.Accounting;
using Erp.Modules.Construction.Entities;
using Erp.Modules.Construction.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Construction.Services
{
    /// <summary>What Construction's documents share: numbers, transactions, and their draft journals in Accounting.</summary>
    internal static class ConstructionPosting
    {
        public const string Module = "Construction";

        /// <summary>Gap-free yearly number, e.g. EXP-2026-0001. Call inside the saving transaction.</summary>
        public static async Task<string> NextNumberAsync(IConstructionUnitOfWork uow, string prefix, DateTime today, string? by)
        {
            var seq = await uow.ConstructionSequences.Query().FirstOrDefaultAsync(s => s.Key == prefix && s.Year == today.Year);
            if (seq is null)
            {
                seq = new ConstructionSequence { Key = prefix, Year = today.Year, CreatedBy = by };
                await uow.ConstructionSequences.AddAsync(seq);
            }
            seq.LastNumber++;
            return $"{prefix}-{today.Year}-{seq.LastNumber:0000}";
        }

        /// <summary>A running master code (CTR-00001), kept with year 0.</summary>
        public static async Task<string> NextMasterCodeAsync(IConstructionUnitOfWork uow, string prefix, string? by)
        {
            var seq = await uow.ConstructionSequences.Query().FirstOrDefaultAsync(s => s.Key == prefix && s.Year == 0);
            if (seq is null)
            {
                seq = new ConstructionSequence { Key = prefix, Year = 0, CreatedBy = by };
                await uow.ConstructionSequences.AddAsync(seq);
            }
            seq.LastNumber++;
            return $"{prefix}-{seq.LastNumber:00000}";
        }

        public static async Task<T> InTransactionAsync<T>(IConstructionUnitOfWork uow, Func<Task<T>> operation)
        {
            try
            {
                return await uow.ExecuteInTransactionAsync(operation);
            }
            catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException
                || ex.InnerException?.Message.Contains("IX_Sequence", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new ConstructionDomainException("Someone else saved at the same moment. Please try again.");
            }
        }

        /// <summary>Sends a draft journal; Accounting's refusal becomes a message for the user.</summary>
        public static async Task SendAsync(IPurchaseAccountingGateway accounting, SystemVoucherRequest request)
        {
            try
            {
                await accounting.CreateDraftJournalAsync(request);
            }
            catch (AccountingRejectedException ex) when (ex.Message.Contains("permission", StringComparison.OrdinalIgnoreCase))
            {
                throw new ConstructionDomainException("Posting sends a journal to Accounting, so it also needs the Accounting permission to create vouchers. Ask an administrator, or leave it as a draft for someone who has it.");
            }
            catch (AccountingRejectedException ex)
            {
                throw new ConstructionDomainException($"Accounting refused the entry: {ex.Message}");
            }
        }

        /// <summary>A document may be reversed only when Accounting holds no live voucher for it (none, or reversed there).</summary>
        public static async Task RequireNoLiveVoucherAsync(IPurchaseAccountingGateway? accounting, string key, string what)
        {
            if (accounting is not null
                && (await accounting.FindAsync(Module, new[] { key })).TryGetValue(key, out var voucher)
                && voucher.Status != "Reversed")
                throw new ConstructionDomainException(voucher.Status == "Posted"
                    ? $"Accounting has posted this {what} (voucher {voucher.VoucherNo}). Reverse that voucher in Accounting first."
                    : $"Accounting has a voucher for this {what} that is not posted (status {voucher.Status}). Delete it in Accounting first.");
        }

        public static async Task<SystemVoucherResult?> FindVoucherAsync(IPurchaseAccountingGateway? accounting, string key) =>
            accounting is not null && (await accounting.FindAsync(Module, new[] { key })).TryGetValue(key, out var v) ? v : null;

        public static string Narrate(string text) => text.Length <= 250 ? text : text[..247] + "...";
    }
}
