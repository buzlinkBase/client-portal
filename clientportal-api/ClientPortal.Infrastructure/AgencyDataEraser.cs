using ClientPortal.Core.Abstractions;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ClientPortal.Infrastructure;

/// <summary>
/// Deletes everything the portal holds for one agency (an HRIS company): every row of every table -- found from the EF model, so a table added
/// later is covered without anyone listing it -- and its uploaded files. Used when two platform operators erase the agency's account. Rows of
/// other agencies are never selected: every table is scoped by <see cref="BaseEntity.AgencyId"/>. Safe to run twice.
/// </summary>
public sealed class AgencyDataEraser(PortalDbContext db, IFileStore files, ILogger<AgencyDataEraser> logger)
{
    public async Task<long> EraseAsync(Guid agencyId, CancellationToken ct)
    {
        if (agencyId == Guid.Empty) throw new ArgumentException("An erasure needs an agency.", nameof(agencyId));

        var types = db.Model.GetEntityTypes()
            .Select(t => t.ClrType)
            .Where(t => typeof(BaseEntity).IsAssignableFrom(t) && !t.IsAbstract)
            .Distinct()
            .ToList();

        long deleted = 0;
        if (db.Database.IsRelational())
        {
            var mysql = db.Database.ProviderName?.Contains("MySql", StringComparison.OrdinalIgnoreCase) == true;
            await db.Database.OpenConnectionAsync(ct);
            try
            {
                // The tables refer to each other; the whole agency is going, so order doesn't matter.
                if (mysql) await db.Database.ExecuteSqlRawAsync("SET FOREIGN_KEY_CHECKS = 0", ct);
                foreach (var type in types) deleted += await EraseTableAsync(type, agencyId, ct);
            }
            finally
            {
                if (mysql) await db.Database.ExecuteSqlRawAsync("SET FOREIGN_KEY_CHECKS = 1", CancellationToken.None);
                await db.Database.CloseConnectionAsync();
            }
        }
        else
        {
            // Non-relational (the in-memory test database): no set-based delete, so remove through the change tracker.
            foreach (var type in types) deleted += await EraseTableAsync(type, agencyId, ct);
            await db.SaveChangesAsync(ct);
        }

        var removedFiles = await files.DeleteFolderAsync($"{agencyId:N}", ct);
        logger.LogInformation("Agency {Agency} erased: {Rows} rows and {Files} files deleted", agencyId, deleted, removedFiles);
        return deleted;
    }

    private Task<int> EraseTableAsync(Type type, Guid agencyId, CancellationToken ct) =>
        (Task<int>)typeof(AgencyDataEraser).GetMethod(nameof(EraseRowsAsync), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .MakeGenericMethod(type)
            .Invoke(this, [agencyId, ct])!;

    private async Task<int> EraseRowsAsync<T>(Guid agencyId, CancellationToken ct) where T : BaseEntity
    {
        var rows = db.Set<T>().IgnoreQueryFilters().Where(r => r.AgencyId == agencyId);
        if (db.Database.IsRelational()) return await rows.ExecuteDeleteAsync(ct);

        var tracked = await rows.ToListAsync(ct);
        db.Set<T>().RemoveRange(tracked);
        return tracked.Count;
    }
}
