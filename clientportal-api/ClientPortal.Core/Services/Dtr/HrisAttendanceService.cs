using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services.Dtr;

/// <summary>One message of attendance from HRIS: posted DTR rows and the clients, sites, posts, guards and headcount they need.</summary>
public sealed record HrisAttendanceUpsert(
    Guid AgencyId,
    IReadOnlyList<ClientIngest> Clients,
    IReadOnlyList<SiteIngest> Sites,
    IReadOnlyList<PostIngest> Posts,
    IReadOnlyList<GuardIngest> Guards,
    IReadOnlyList<ScheduleIngest> Schedules,
    IReadOnlyList<DtrIngest> Records);

public interface IHrisAttendanceService
{
    /// <summary>Adds or replaces HRIS's rows, parents first. The result counts the time-log rows; refused parents are listed among its errors.</summary>
    Task<IngestResult> UpsertAsync(HrisAttendanceUpsert upsert, CancellationToken ct = default);

    /// <summary>Drops rows HRIS deleted or unposted (see <see cref="IIngestionService.RemoveDtrAsync"/>).</summary>
    Task<IngestResult> RemoveAsync(Guid agencyId, IReadOnlyList<string> externalIds, CancellationToken ct = default);
}

/// <summary>
/// HRIS sends attendance over the message bus instead of the API-key ingest endpoints, so it has no key to name it. Its rows are written under
/// a fixed source, "HRIS", through the same <see cref="IIngestionService"/> rules as any integration (re-sending changes nothing, locked rows
/// are refused). The source is kept as a key-less <see cref="IntegrationSource"/> so the agency sees where its time logs came from.
/// </summary>
public sealed class HrisAttendanceService(IPortalDb db, IIngestionService ingest, TimeProvider clock) : IHrisAttendanceService
{
    public const string SourceName = "HRIS";
    private const int MaxErrors = 50;

    public async Task<IngestResult> UpsertAsync(HrisAttendanceUpsert upsert, CancellationToken ct = default)
    {
        var ctx = await ContextAsync(upsert.AgencyId, ct);
        var parentErrors = new List<IngestRowError>();

        // The ingest service refuses an empty batch, so a part with nothing of a kind skips it.
        if (upsert.Clients.Count > 0) parentErrors.AddRange((await ingest.UpsertClientsAsync(ctx, upsert.Clients, ct)).Errors);
        if (upsert.Sites.Count > 0) parentErrors.AddRange((await ingest.UpsertSitesAsync(ctx, upsert.Sites, ct)).Errors);
        if (upsert.Posts.Count > 0) parentErrors.AddRange((await ingest.UpsertPostsAsync(ctx, upsert.Posts, ct)).Errors);
        if (upsert.Guards.Count > 0) parentErrors.AddRange((await ingest.UpsertGuardsAsync(ctx, upsert.Guards, ct)).Errors);
        if (upsert.Schedules.Count > 0) parentErrors.AddRange((await ingest.UpsertSchedulesAsync(ctx, upsert.Schedules, ct)).Errors);
        if (upsert.Records.Count == 0)
            return new IngestResult(0, 0, parentErrors.Take(MaxErrors).ToList());

        var records = await ingest.UpsertDtrAsync(ctx, upsert.Records, ct);
        return new IngestResult(records.Accepted, records.Rejected, parentErrors.Concat(records.Errors).Take(MaxErrors).ToList());
    }

    public async Task<IngestResult> RemoveAsync(Guid agencyId, IReadOnlyList<string> externalIds, CancellationToken ct = default)
    {
        if (externalIds.Count == 0)
            return new IngestResult(0, 0, []);
        var result = await ingest.RemoveDtrAsync(await ContextAsync(agencyId, ct), externalIds, ct);
        return result with { Errors = result.Errors.Take(MaxErrors).ToList() };
    }

    private Task<IngestContext> ContextAsync(Guid agencyId, CancellationToken ct) => SourceContextAsync(db, agencyId, clock, ct);

    /// <summary>The ingest context HRIS writes under, creating its key-less source the first time. Shared with the live feed.</summary>
    public static async Task<IngestContext> SourceContextAsync(IPortalDb db, Guid agencyId, TimeProvider clock, CancellationToken ct)
    {
        var source = await db.IntegrationSources.FirstOrDefaultAsync(s => s.AgencyId == agencyId && s.Name == SourceName, ct);
        if (source is null)
        {
            var now = clock.GetUtcNow().UtcDateTime;
            // No key: KeyHash is empty so nothing can ever sign in with it, and the prefix only has to be unique.
            source = new IntegrationSource
            {
                AgencyId = agencyId, Name = SourceName, KeyPrefix = $"hris{agencyId:N}"[..16], KeyHash = string.Empty, IsActive = false,
                CreatedAt = now, UpdatedAt = now,
            };
            db.IntegrationSources.Add(source);
            await db.SaveChangesAsync(ct);
        }
        else
        {
            source.LastUsedAt = clock.GetUtcNow().UtcDateTime;
        }
        // Rows are keyed by the name, so they stay HRIS's even if the agency later gives this source a key and uses it over HTTP.
        return new IngestContext(agencyId, source.Id, SourceName);
    }
}
