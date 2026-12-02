using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.PurchaseInventory.Services
{
    /// <summary>
    /// Gap-free document numbers per type and year (RFQ-2026-0001). Call it inside the transaction that saves the document, so a
    /// failed save gives the number back. Two people taking the very first number of a year at once collide on the unique index.
    /// </summary>
    public static class DocumentNumbers
    {
        public static async Task<string> NextAsync(IPurchaseInventoryUnitOfWork uow, string key, string prefix, DateTime today, string? by)
        {
            var seq = await uow.PiSequences.Query().FirstOrDefaultAsync(s => s.Key == key && s.Year == today.Year);
            if (seq is null)
            {
                seq = new PiSequence { Key = key, Year = today.Year, CreatedBy = by };
                await uow.PiSequences.AddAsync(seq);
            }
            seq.LastNumber++;
            return $"{prefix}-{today.Year}-{seq.LastNumber:0000}";
        }
    }
}
