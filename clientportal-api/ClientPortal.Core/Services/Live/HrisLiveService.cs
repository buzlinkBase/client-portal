using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Services.Dtr;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services.Live;

public sealed record LivePunchIngest(
    string ExternalId, string ClientExternalId, string SiteExternalId, string? PostExternalId, string GuardExternalId, DateTime At, string Source, string? Device);

public sealed record ShiftPlanIngest(string PostExternalId, DateOnly WorkDate, string ShiftName, DateTime? Start, DateTime? End, int RequiredHeadcount);

public sealed record AssignmentIngest(string PostExternalId, string GuardExternalId, string Role, DateOnly From, DateOnly? To, string? EventTag);

/// <summary>Punches HRIS just saved, with the parents they need.</summary>
public sealed record HrisPunchBatch(
    Guid AgencyId,
    IReadOnlyList<ClientIngest> Clients,
    IReadOnlyList<SiteIngest> Sites,
    IReadOnlyList<PostIngest> Posts,
    IReadOnlyList<GuardIngest> Guards,
    IReadOnlyList<LivePunchIngest> Punches);

/// <summary>A client's planned manning for some days: the shifts its posts need and who is deployed.</summary>
public sealed record HrisManning(
    Guid AgencyId,
    DateOnly From,
    DateOnly To,
    IReadOnlyList<ClientIngest> Clients,
    IReadOnlyList<SiteIngest> Sites,
    IReadOnlyList<PostIngest> Posts,
    IReadOnlyList<GuardIngest> Guards,
    IReadOnlyList<ShiftPlanIngest> Shifts,
    IReadOnlyList<AssignmentIngest> Assignments);

public interface IHrisLiveService
{
    /// <summary>Stores punches for live monitoring (a punch sent again is ignored) and tells the clients' open dashboards.</summary>
    Task<IngestResult> RecordPunchesAsync(HrisPunchBatch batch, CancellationToken ct = default);

    /// <summary>Replaces the planned shifts and deployments of the posts sent, for the days sent.</summary>
    Task<IngestResult> ApplyManningAsync(HrisManning manning, CancellationToken ct = default);
}

/// <summary>
/// HRIS's live feed: punches as they happen and the manning planned for the coming days. Parents (clients, sites, posts, guards) go through
/// the same ingest rules as the DTR feed, under the same "HRIS" source, so both feeds share them.
/// </summary>
public sealed class HrisLiveService(IPortalDb db, IIngestionService ingest, ILiveEvents live, TimeProvider clock) : IHrisLiveService
{
    private const int MaxErrors = 50;

    public async Task<IngestResult> RecordPunchesAsync(HrisPunchBatch batch, CancellationToken ct = default)
    {
        var ctx = await HrisAttendanceService.SourceContextAsync(db, batch.AgencyId, clock, ct);
        var errors = await UpsertParentsAsync(ctx, batch.Clients, batch.Sites, batch.Posts, batch.Guards, ct);
        if (batch.Punches.Count == 0)
            return new IngestResult(0, 0, errors.Take(MaxErrors).ToList());

        var refs = await RefsAsync(ctx.AgencyId, batch.Punches.Select(p => p.ClientExternalId), batch.Punches.Select(p => p.SiteExternalId),
            batch.Punches.Select(p => p.PostExternalId).OfType<string>(), batch.Punches.Select(p => p.GuardExternalId), ct);
        var ids = batch.Punches.Select(p => p.ExternalId).ToList();
        var known = (await db.LivePunches.Where(p => p.AgencyId == ctx.AgencyId && p.SourceName == ctx.SourceName && ids.Contains(p.ExternalId))
            .Select(p => p.ExternalId).ToListAsync(ct)).ToHashSet();

        var now = clock.GetUtcNow().UtcDateTime;
        var accepted = 0;
        var touched = new HashSet<Guid>();
        foreach (var row in batch.Punches)
        {
            if (string.IsNullOrWhiteSpace(row.ExternalId))
            {
                errors.Add(new IngestRowError("", "ExternalId is required."));
                continue;
            }
            if (!known.Add(row.ExternalId))
            {
                accepted++; // already here: sending it again changes nothing
                continue;
            }
            if (!refs.Clients.TryGetValue(row.ClientExternalId, out var client) || !refs.Sites.TryGetValue(row.SiteExternalId, out var site) || site.ClientId != client.Id)
            {
                errors.Add(new IngestRowError(row.ExternalId, $"Unknown site '{row.SiteExternalId}' for this client."));
                continue;
            }
            if (!refs.Guards.TryGetValue(row.GuardExternalId, out var guard))
            {
                errors.Add(new IngestRowError(row.ExternalId, $"Unknown guard '{row.GuardExternalId}'."));
                continue;
            }
            var post = row.PostExternalId is { } p && refs.Posts.TryGetValue(p, out var found) && found.SiteId == site.Id ? found : null;

            db.LivePunches.Add(new LivePunch
            {
                AgencyId = ctx.AgencyId, ClientId = client.Id, SiteId = site.Id, PostId = post?.Id, GuardId = guard.Id, At = row.At,
                Source = Clip(row.Source, 20) ?? "Other", Device = Clip(row.Device, 100), SourceName = ctx.SourceName, ExternalId = row.ExternalId,
                CreatedAt = now, UpdatedAt = now,
            });
            touched.Add(client.Id);
            accepted++;
        }

        await db.SaveChangesAsync(ct);
        await TellAsync(touched, ct);
        return new IngestResult(accepted, batch.Punches.Count - accepted, errors.Take(MaxErrors).ToList());
    }

    public async Task<IngestResult> ApplyManningAsync(HrisManning manning, CancellationToken ct = default)
    {
        if (manning.To < manning.From)
            return new IngestResult(0, 0, [new IngestRowError("", "The end date is before the start date.")]);

        var ctx = await HrisAttendanceService.SourceContextAsync(db, manning.AgencyId, clock, ct);
        var errors = await UpsertParentsAsync(ctx, manning.Clients, manning.Sites, manning.Posts, manning.Guards, ct);
        var postKeys = manning.Posts.Select(p => p.ExternalId).Concat(manning.Shifts.Select(s => s.PostExternalId)).Concat(manning.Assignments.Select(a => a.PostExternalId));
        var refs = await RefsAsync(ctx.AgencyId, [], [], postKeys.OfType<string>(), manning.Assignments.Select(a => a.GuardExternalId), ct);
        var postIds = refs.Posts.Values.Select(p => p.Id).ToList();
        var now = clock.GetUtcNow().UtcDateTime;

        // The plan replaces what an earlier plan said about these posts and days; schedules that came with DTR batches are kept.
        var existing = await db.ScheduledShifts.Where(s => postIds.Contains(s.PostId) && s.WorkDate >= manning.From && s.WorkDate <= manning.To).ToListAsync(ct);
        var accepted = 0;
        var kept = new HashSet<Guid>();
        foreach (var row in manning.Shifts)
        {
            var name = (row.ShiftName ?? string.Empty).Trim();
            if (!refs.Posts.TryGetValue(row.PostExternalId ?? "", out var post))
            {
                errors.Add(new IngestRowError(row.PostExternalId ?? "", "Unknown post."));
                continue;
            }
            if (name.Length == 0 || row.RequiredHeadcount < 0 || row.WorkDate < manning.From || row.WorkDate > manning.To)
            {
                errors.Add(new IngestRowError(row.PostExternalId!, "Each shift needs a name, a headcount of zero or more, and a day inside the plan."));
                continue;
            }

            var shift = existing.FirstOrDefault(s => s.PostId == post.Id && s.WorkDate == row.WorkDate && s.ShiftName == name);
            if (shift is null)
            {
                shift = new ScheduledShift
                {
                    AgencyId = ctx.AgencyId, ClientId = post.ClientId, SiteId = post.SiteId, PostId = post.Id, WorkDate = row.WorkDate, ShiftName = name, CreatedAt = now,
                };
                db.ScheduledShifts.Add(shift);
                existing.Add(shift);
            }
            if (shift.StartAt != row.Start)
                shift.AlertedAt = null; // a moved shift is judged afresh
            shift.RequiredHeadcount = row.RequiredHeadcount;
            shift.StartAt = row.Start;
            shift.EndAt = row.End is { } end && row.Start is { } start && end <= start ? end.AddDays(1) : row.End;
            shift.Planned = true;
            shift.Source = ctx.SourceName;
            shift.UpdatedAt = now;
            kept.Add(shift.Id);
            accepted++;
        }
        db.ScheduledShifts.RemoveRange(existing.Where(s => s.Planned && !kept.Contains(s.Id)));

        db.PostAssignments.RemoveRange(await db.PostAssignments.Where(a => a.SourceName == ctx.SourceName && postIds.Contains(a.PostId)).ToListAsync(ct));
        foreach (var row in manning.Assignments)
        {
            if (!refs.Posts.TryGetValue(row.PostExternalId ?? "", out var post) || !refs.Guards.TryGetValue(row.GuardExternalId ?? "", out var guard))
            {
                errors.Add(new IngestRowError(row.GuardExternalId ?? "", "Unknown post or guard for a deployment."));
                continue;
            }
            db.PostAssignments.Add(new PostAssignment
            {
                AgencyId = ctx.AgencyId, ClientId = post.ClientId, SiteId = post.SiteId, PostId = post.Id, GuardId = guard.Id, Role = Clip(row.Role, 30) ?? "Regular",
                From = row.From, To = row.To, EventTag = Clip(row.EventTag, 200), SourceName = ctx.SourceName, CreatedAt = now, UpdatedAt = now,
            });
        }

        await db.SaveChangesAsync(ct);
        await TellAsync(refs.Posts.Values.Select(p => p.ClientId).ToHashSet(), ct);
        return new IngestResult(accepted, manning.Shifts.Count - accepted, errors.Take(MaxErrors).ToList());
    }

    private async Task<List<IngestRowError>> UpsertParentsAsync(
        IngestContext ctx, IReadOnlyList<ClientIngest> clients, IReadOnlyList<SiteIngest> sites, IReadOnlyList<PostIngest> posts, IReadOnlyList<GuardIngest> guards,
        CancellationToken ct)
    {
        // The ingest service refuses an empty batch, so a kind with nothing in it is skipped.
        var errors = new List<IngestRowError>();
        if (clients.Count > 0) errors.AddRange((await ingest.UpsertClientsAsync(ctx, clients, ct)).Errors);
        if (sites.Count > 0) errors.AddRange((await ingest.UpsertSitesAsync(ctx, sites, ct)).Errors);
        if (posts.Count > 0) errors.AddRange((await ingest.UpsertPostsAsync(ctx, posts, ct)).Errors);
        if (guards.Count > 0) errors.AddRange((await ingest.UpsertGuardsAsync(ctx, guards, ct)).Errors);
        return errors;
    }

    private sealed record Refs(
        Dictionary<string, Client> Clients, Dictionary<string, Site> Sites, Dictionary<string, Post> Posts, Dictionary<string, Guard> Guards);

    private async Task<Refs> RefsAsync(
        Guid agencyId, IEnumerable<string> clients, IEnumerable<string> sites, IEnumerable<string> posts, IEnumerable<string> guards, CancellationToken ct)
    {
        var c = clients.Distinct().ToList();
        var s = sites.Distinct().ToList();
        var p = posts.Distinct().ToList();
        var g = guards.Distinct().ToList();
        return new Refs(
            await db.Clients.Where(x => x.AgencyId == agencyId && x.ExternalId != null && c.Contains(x.ExternalId)).ToDictionaryAsync(x => x.ExternalId!, ct),
            await db.Sites.Where(x => x.AgencyId == agencyId && x.ExternalId != null && s.Contains(x.ExternalId)).ToDictionaryAsync(x => x.ExternalId!, ct),
            await db.Posts.Where(x => x.AgencyId == agencyId && x.ExternalId != null && p.Contains(x.ExternalId)).ToDictionaryAsync(x => x.ExternalId!, ct),
            await db.Guards.Where(x => x.AgencyId == agencyId && x.ExternalId != null && g.Contains(x.ExternalId)).ToDictionaryAsync(x => x.ExternalId!, ct));
    }

    private async Task TellAsync(IEnumerable<Guid> clientIds, CancellationToken ct)
    {
        foreach (var clientId in clientIds)
        {
            try
            {
                await live.AttendanceUpdatedAsync(clientId, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Saved; open dashboards catch up on their next refresh.
            }
        }
    }

    private static string? Clip(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().Length <= max ? value.Trim() : value.Trim()[..max];
}
