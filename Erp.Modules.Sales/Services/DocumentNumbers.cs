using Erp.Modules.Sales.Entities;
using Erp.Modules.Sales.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Sales.Services
{
    /// <summary>
    /// Gap-free document numbers per type and year (INV-2026-0001), same rules as Purchase &amp; Inventory's: call it inside the
    /// transaction that saves the document, so a failed save gives the number back. Two people taking the very first number of a
    /// year at once collide on the unique index.
    /// </summary>
    public static class DocumentNumbers
    {
        public static async Task<string> NextAsync(ISalesUnitOfWork uow, string key, string prefix, DateTime today, string? by)
        {
            var seq = await uow.SalesSequences.Query().FirstOrDefaultAsync(s => s.Key == key && s.Year == today.Year);
            if (seq is null)
            {
                seq = new SalesSequence { Key = key, Year = today.Year, CreatedBy = by };
                await uow.SalesSequences.AddAsync(seq);
            }
            seq.LastNumber++;
            return $"{prefix}-{today.Year}-{seq.LastNumber:0000}";
        }

        /// <summary>A running code for master data, not reset each year (CUS-00001). Kept in the same table with year 0.</summary>
        public static async Task<string> NextMasterAsync(ISalesUnitOfWork uow, string key, string prefix, string? by)
        {
            var seq = await uow.SalesSequences.Query().FirstOrDefaultAsync(s => s.Key == key && s.Year == 0);
            if (seq is null)
            {
                seq = new SalesSequence { Key = key, Year = 0, CreatedBy = by };
                await uow.SalesSequences.AddAsync(seq);
            }
            seq.LastNumber++;
            await uow.SaveChangesAsync();   // so a second call in the same transaction finds the row
            return $"{prefix}-{seq.LastNumber:00000}";
        }
    }
}
