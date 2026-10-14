using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Core.Services.Billing;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services.Operations;

public interface IManpowerService
{
    Task<IReadOnlyList<ManpowerRequestDto>> ListAsync(Actor actor, Guid? clientId, ManpowerRequestStatus? status, CancellationToken ct = default);
    Task<ManpowerRequestDto> CreateAsync(Actor actor, CreateManpowerRequest request, CancellationToken ct = default);
    Task<ManpowerRequestDto> CancelAsync(Actor actor, Guid id, CancellationToken ct = default);
    Task<ManpowerRequestDto> DecideAsync(Actor actor, Guid id, DecideManpowerRequest request, CancellationToken ct = default);

    /// <summary>Agency staff mark an approved request as handed to scheduling (when they schedule it by hand rather than through the ingestion API).</summary>
    Task<ManpowerRequestDto> DispatchAsync(Actor actor, Guid id, CancellationToken ct = default);

    // For the scheduling system, over the ingestion API key.
    Task<IReadOnlyList<DispatchRequestDto>> PendingDispatchAsync(IngestContext ctx, CancellationToken ct = default);
    Task MarkDispatchedAsync(IngestContext ctx, Guid id, CancellationToken ct = default);
}

/// <summary>
/// Clients ask for extra guards or a schedule change; the agency approves or declines with a note; approved requests are handed on to the scheduling
/// system, which picks them up through the ingestion API and marks them dispatched.
/// </summary>
public sealed class ManpowerService(IPortalDb db, IActivityRecorder activity, TimeProvider clock) : IManpowerService
{
    public async Task<IReadOnlyList<ManpowerRequestDto>> ListAsync(Actor actor, Guid? clientId, ManpowerRequestStatus? status, CancellationToken ct = default)
    {
        var q = db.ManpowerRequests.Where(r => r.AgencyId == actor.AgencyId);
        if (actor.IsAgency)
        {
            BillingGuard.RequireAgency(actor, AgencyPermissions.OperationsView);
            if (clientId is { } c) q = q.Where(r => r.ClientId == c);
        }
        else
        {
            await OpsAccess.RequireClientAsync(db, actor, Permissions.ManpowerRequest, PortalModule.Manpower, ct);
            q = q.Where(r => r.ClientId == actor.ClientId);
        }
        if (status is { } s) q = q.Where(r => r.Status == s);
        return await MapAsync(await q.OrderByDescending(r => r.CreatedAt).Take(300).ToListAsync(ct), ct);
    }

    public async Task<ManpowerRequestDto> CreateAsync(Actor actor, CreateManpowerRequest request, CancellationToken ct = default)
    {
        await OpsAccess.RequireClientAsync(db, actor, Permissions.ManpowerRequest, PortalModule.Manpower, ct);
        var sites = await OpsAccess.SiteIdsAsync(db, actor, ct);
        if (!sites.Contains(request.SiteId))
            throw new PortalException("Site not found.", 404);

        var reason = (request.Reason ?? string.Empty).Trim();
        if (reason.Length < 3)
            throw new PortalException("Say why the request is needed.");
        if (request.ToDate < request.FromDate)
            throw new PortalException("The end date is before the start date.");
        if (request.ToDate < LocalClock.Today(clock))
            throw new PortalException("The request is for dates that have already passed.");
        if (request.StartTime is not null != request.EndTime is not null)
            throw new PortalException("Give both a start and an end time, or neither.");
        if (request.Kind == ManpowerRequestKind.ExtraGuards && request.GuardsNeeded is < 1 or > 200)
            throw new PortalException("Ask for between 1 and 200 guards.");
        if (request.Kind == ManpowerRequestKind.ScheduleChange && string.IsNullOrWhiteSpace(request.Details))
            throw new PortalException("Describe the schedule change you need.");

        var now = clock.GetUtcNow().UtcDateTime;
        var row = new ManpowerRequest
        {
            AgencyId = actor.AgencyId, ClientId = actor.ClientId!.Value, SiteId = request.SiteId, Kind = request.Kind, FromDate = request.FromDate, ToDate = request.ToDate,
            StartTime = request.StartTime, EndTime = request.EndTime, GuardsNeeded = request.Kind == ManpowerRequestKind.ExtraGuards ? request.GuardsNeeded : 0,
            Permanent = request.Kind == ManpowerRequestKind.ScheduleChange && request.Permanent, Reason = reason, Details = request.Details?.Trim(),
            Status = ManpowerRequestStatus.Pending, RaisedBy = actor.Name, RaisedByUserId = actor.UserId!.Value, CreatedAt = now, UpdatedAt = now,
        };
        db.ManpowerRequests.Add(row);
        activity.Record(actor.AgencyId, actor.ClientId.Value, actor.UserId, "manpower.requested", "manpower", $"{request.Kind}: {reason}", entityId: row.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return (await MapAsync([row], ct))[0];
    }

    public async Task<ManpowerRequestDto> CancelAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        await OpsAccess.RequireClientAsync(db, actor, Permissions.ManpowerRequest, PortalModule.Manpower, ct);
        var row = await db.ManpowerRequests.FirstOrDefaultAsync(r => r.Id == id && r.ClientId == actor.ClientId && r.AgencyId == actor.AgencyId, ct) ?? throw new PortalException("Request not found.", 404);
        if (row.Status != ManpowerRequestStatus.Pending)
            throw new PortalException("Only a request that has not been decided can be cancelled.", 409);

        row.Status = ManpowerRequestStatus.Cancelled;
        row.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        return (await MapAsync([row], ct))[0];
    }

    public async Task<ManpowerRequestDto> DecideAsync(Actor actor, Guid id, DecideManpowerRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.OperationsManage);
        var row = await db.ManpowerRequests.FirstOrDefaultAsync(r => r.Id == id && r.AgencyId == actor.AgencyId, ct) ?? throw new PortalException("Request not found.", 404);
        if (row.Status != ManpowerRequestStatus.Pending)
            throw new PortalException("This request has already been decided or cancelled.", 409);
        var note = request.Note?.Trim();
        if (!request.Approve && string.IsNullOrEmpty(note))
            throw new PortalException("Tell the client why the request is declined.");

        var now = clock.GetUtcNow().UtcDateTime;
        row.Status = request.Approve ? ManpowerRequestStatus.Approved : ManpowerRequestStatus.Declined;
        row.DecisionNote = note;
        row.DecidedBy = actor.Name;
        row.DecidedAt = now;
        row.UpdatedAt = now;
        activity.Record(row.AgencyId, row.ClientId, actor.UserId, request.Approve ? "manpower.approved" : "manpower.declined", "manpower", note, entityId: row.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return (await MapAsync([row], ct))[0];
    }

    public async Task<ManpowerRequestDto> DispatchAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.OperationsManage);
        var row = await db.ManpowerRequests.FirstOrDefaultAsync(r => r.Id == id && r.AgencyId == actor.AgencyId, ct) ?? throw new PortalException("Request not found.", 404);
        if (row.Status != ManpowerRequestStatus.Approved)
            throw new PortalException("Only an approved request can be marked as scheduled.", 409);

        var now = clock.GetUtcNow().UtcDateTime;
        row.DispatchedAt ??= now;
        row.UpdatedAt = now;
        activity.Record(row.AgencyId, row.ClientId, actor.UserId, "manpower.scheduled", "manpower", null, entityId: row.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return (await MapAsync([row], ct))[0];
    }

    public async Task<IReadOnlyList<DispatchRequestDto>> PendingDispatchAsync(IngestContext ctx, CancellationToken ct = default)
    {
        var rows = await db.ManpowerRequests.Where(r => r.AgencyId == ctx.AgencyId && r.Status == ManpowerRequestStatus.Approved && r.DispatchedAt == null).OrderBy(r => r.DecidedAt).Take(200).ToListAsync(ct);
        var siteIds = rows.Select(r => r.SiteId).Distinct().ToList();
        var clientIds = rows.Select(r => r.ClientId).Distinct().ToList();
        var sites = await db.Sites.Where(s => siteIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var clients = await db.Clients.Where(c => clientIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);

        return rows.Select(r => new DispatchRequestDto(r.Id, sites.GetValueOrDefault(r.SiteId)?.ExternalId, sites.GetValueOrDefault(r.SiteId)?.Name ?? "—", clients.GetValueOrDefault(r.ClientId)?.ExternalId,
            r.Kind, r.FromDate, r.ToDate, r.StartTime, r.EndTime, r.GuardsNeeded, r.Permanent, r.Reason, r.Details)).ToList();
    }

    public async Task MarkDispatchedAsync(IngestContext ctx, Guid id, CancellationToken ct = default)
    {
        var row = await db.ManpowerRequests.FirstOrDefaultAsync(r => r.Id == id && r.AgencyId == ctx.AgencyId && r.Status == ManpowerRequestStatus.Approved, ct)
                  ?? throw new PortalException("Request not found.", 404);
        row.DispatchedAt ??= clock.GetUtcNow().UtcDateTime;
        row.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
    }

    private async Task<IReadOnlyList<ManpowerRequestDto>> MapAsync(IReadOnlyList<ManpowerRequest> rows, CancellationToken ct)
    {
        var siteIds = rows.Select(r => r.SiteId).Distinct().ToList();
        var clientIds = rows.Select(r => r.ClientId).Distinct().ToList();
        var sites = await db.Sites.Where(s => siteIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var clients = await db.Clients.Where(c => clientIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        return rows.Select(r => new ManpowerRequestDto(r.Id, r.ClientId, clients.GetValueOrDefault(r.ClientId, "—"), r.SiteId, sites.GetValueOrDefault(r.SiteId, "—"), r.Kind, r.FromDate, r.ToDate,
            r.StartTime, r.EndTime, r.GuardsNeeded, r.Permanent, r.Reason, r.Details, r.Status, r.RaisedBy, r.CreatedAt, r.DecisionNote, r.DecidedBy, r.DecidedAt, r.DispatchedAt)).ToList();
    }
}

