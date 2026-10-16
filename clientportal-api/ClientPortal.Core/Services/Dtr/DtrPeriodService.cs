using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services.Dtr;

public interface IDtrPeriodService
{
    Task<IReadOnlyList<PeriodDto>> ListAsync(Actor actor, Guid? clientId, CancellationToken ct = default);
    Task<IReadOnlyList<BlockingRecord>> PreviewAsync(Actor actor, VerifyPeriodRequest request, CancellationToken ct = default);
    Task<PeriodDto> VerifyAsync(Actor actor, VerifyPeriodRequest request, CancellationToken ct = default);
    Task ReopenAsync(Actor actor, Guid periodId, CancellationToken ct = default);
    Task<PeriodDto> SignOffAsync(Actor actor, Guid periodId, CancellationToken ct = default);
    Task<FlagDto> AddFlagAsync(Actor actor, Guid recordId, FlagRequest request, CancellationToken ct = default);
    Task ResolveFlagAsync(Actor actor, Guid flagId, CancellationToken ct = default);
    Task<IReadOnlyList<ClientFlagDto>> ListFlagsAsync(Actor actor, Guid? clientId, bool includeResolved, CancellationToken ct = default);
}

/// <summary>Agency verifies (and locks) a period of time logs; the client's reviewers flag lines and sign the period off.</summary>
public sealed class DtrPeriodService(IPortalDb db, IActivityRecorder activity, TimeProvider clock, INotificationService? notifications = null) : IDtrPeriodService
{
    public async Task<IReadOnlyList<PeriodDto>> ListAsync(Actor actor, Guid? clientId, CancellationToken ct = default)
    {
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        ClientScope.Require(actor, Permissions.TimeLogsView);
        var periods = await db.DtrPeriods.Where(p => p.ClientId == client.Id).OrderByDescending(p => p.From).ToListAsync(ct);
        return periods.Select(Map).ToList();
    }

    public async Task<IReadOnlyList<BlockingRecord>> PreviewAsync(Actor actor, VerifyPeriodRequest request, CancellationToken ct = default)
    {
        RequireAgency(actor);
        var client = await ClientScope.ResolveAsync(db, actor, request.ClientId, ct);
        var records = await PendingAsync(client.Id, request, ct);
        return await BlockersAsync(records, ct);
    }

    public async Task<PeriodDto> VerifyAsync(Actor actor, VerifyPeriodRequest request, CancellationToken ct = default)
    {
        RequireAgency(actor);
        var client = await ClientScope.ResolveAsync(db, actor, request.ClientId, ct);
        if (request.To < request.From)
            throw new PortalException("The end date is before the start date.");
        if (request.SiteId is { } siteId && !await db.Sites.AnyAsync(s => s.Id == siteId && s.ClientId == client.Id, ct))
            throw new PortalException("Site not found.", 404);

        var overlapping = await db.DtrPeriods.AnyAsync(p => p.ClientId == client.Id && p.From <= request.To && p.To >= request.From
                                                            && (p.SiteId == null || request.SiteId == null || p.SiteId == request.SiteId), ct);
        if (overlapping)
            throw new PortalException("Part of this range is already in a verified period. Reopen that period first.", 409);

        var records = await PendingAsync(client.Id, request, ct);
        if (records.Count == 0)
            throw new PortalException("There are no time logs in this range to verify.", 409);
        var blockers = await BlockersAsync(records, ct);
        if (blockers.Count > 0)
            throw new PortalException($"{blockers.Count} time log(s) have missing or duplicate punches. Fix them at the source, then verify again.", 409);

        var now = clock.GetUtcNow().UtcDateTime;
        var period = new DtrPeriod
        {
            AgencyId = client.AgencyId, ClientId = client.Id, SiteId = request.SiteId, From = request.From, To = request.To,
            Status = PeriodStatus.Verified, VerifiedBy = actor.Name, VerifiedAt = now, CreatedAt = now, UpdatedAt = now,
        };
        db.DtrPeriods.Add(period);
        foreach (var record in records)
        {
            record.Status = DtrStatus.Verified;
            record.PeriodId = period.Id;
            record.UpdatedAt = now;
        }
        activity.Record(client.AgencyId, client.Id, actor.UserId, "dtr.verified", "period", $"{request.From:yyyy-MM-dd}..{request.To:yyyy-MM-dd} {records.Count} logs");
        await db.SaveChangesAsync(ct);

        // The client's reviewers are waiting on this: it is theirs to sign off.
        if (notifications is not null)
            await notifications.NotifyClientAsync(client.AgencyId, client.Id, "dtr.verified", "A time-log period is ready for your sign-off",
                $"{request.From:MMM d} to {request.To:MMM d, yyyy}, {records.Count} time logs.", "/time-logs", Permissions.TimeLogsSignoff, period.Id, ct);
        return Map(period);
    }

    public async Task ReopenAsync(Actor actor, Guid periodId, CancellationToken ct = default)
    {
        RequireAgency(actor);
        var period = await LoadAsync(actor, periodId, ct);
        if (period.Status == PeriodStatus.SignedOff)
            throw new PortalException("The client already signed this period off, so it cannot be reopened.", 409);

        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var record in await db.DtrRecords.Where(r => r.PeriodId == period.Id).ToListAsync(ct))
        {
            record.Status = DtrStatus.Pending;
            record.PeriodId = null;
            record.UpdatedAt = now;
        }
        db.DtrPeriods.Remove(period);
        activity.Record(period.AgencyId, period.ClientId, actor.UserId, "dtr.reopened", "period", $"{period.From:yyyy-MM-dd}..{period.To:yyyy-MM-dd}");
        await db.SaveChangesAsync(ct);

        // Whoever was about to sign it off (or had it open) should know it is being redone.
        if (notifications is not null)
            await notifications.NotifyClientAsync(period.AgencyId, period.ClientId, "dtr.reopened", "A verified time-log period was reopened",
                $"{period.From:MMM d} to {period.To:MMM d, yyyy} will be verified again.", "/time-logs", Permissions.TimeLogsView, period.Id, ct);
    }

    public async Task<PeriodDto> SignOffAsync(Actor actor, Guid periodId, CancellationToken ct = default)
    {
        if (actor.IsAgency)
            throw new PortalException("Only the client can sign off a period.", 403);
        ClientScope.Require(actor, Permissions.TimeLogsSignoff);
        var period = await LoadAsync(actor, periodId, ct);
        if (period.Status != PeriodStatus.Verified)
            throw new PortalException("This period is not waiting for sign-off.", 409);

        // A reviewer may only sign off periods made entirely of sites they are assigned to.
        if (!actor.IsClientAdmin)
        {
            var mine = await db.UserSites.Where(a => a.UserId == actor.UserId).Select(a => a.SiteId).ToListAsync(ct);
            var sitesInPeriod = await db.DtrRecords.Where(r => r.PeriodId == period.Id).Select(r => r.SiteId).Distinct().ToListAsync(ct);
            if (sitesInPeriod.Any(s => !mine.Contains(s)))
                throw new PortalException("This period includes sites you are not assigned to.", 403);
        }

        var now = clock.GetUtcNow().UtcDateTime;
        period.Status = PeriodStatus.SignedOff;
        period.SignedOffBy = actor.Name;
        period.SignedOffByUserId = actor.UserId;
        period.SignedOffAt = now;
        period.UpdatedAt = now;
        foreach (var record in await db.DtrRecords.Where(r => r.PeriodId == period.Id).ToListAsync(ct))
        {
            record.Status = DtrStatus.SignedOff;
            record.UpdatedAt = now;
        }
        activity.Record(period.AgencyId, period.ClientId, actor.UserId, "dtr.signed-off", "period", $"{period.From:yyyy-MM-dd}..{period.To:yyyy-MM-dd}");
        await db.SaveChangesAsync(ct);
        return Map(period);
    }

    public async Task<FlagDto> AddFlagAsync(Actor actor, Guid recordId, FlagRequest request, CancellationToken ct = default)
    {
        ClientScope.Require(actor, Permissions.TimeLogsReview);
        var comment = (request.Comment ?? string.Empty).Trim();
        if (comment.Length is 0 or > 1000)
            throw new PortalException("Write a comment of up to 1000 characters.");

        var record = await db.DtrRecords.FirstOrDefaultAsync(r => r.Id == recordId && r.AgencyId == actor.AgencyId, ct)
                     ?? throw new PortalException("Record not found.", 404);
        if (!actor.IsAgency)
        {
            if (record.ClientId != actor.ClientId)
                throw new PortalException("Record not found.", 404);
            if (!actor.IsClientAdmin && !await db.UserSites.AnyAsync(a => a.UserId == actor.UserId && a.SiteId == record.SiteId, ct))
                throw new PortalException("Record not found.", 404);
        }
        if (record.Status == DtrStatus.SignedOff)
            throw new PortalException("This period is already signed off. Raise a dispute instead.", 409);

        var now = clock.GetUtcNow().UtcDateTime;
        var flag = new DtrFlag
        {
            AgencyId = record.AgencyId, DtrRecordId = record.Id, ClientId = record.ClientId, UserId = actor.UserId ?? Guid.Empty,
            UserName = actor.Name, Comment = comment, At = now, CreatedAt = now, UpdatedAt = now,
        };
        db.DtrFlags.Add(flag);
        activity.Record(record.AgencyId, record.ClientId, actor.UserId, "dtr.flagged", "dtr", $"{record.WorkDate:yyyy-MM-dd} {comment[..Math.Min(comment.Length, 80)]}");
        await db.SaveChangesAsync(ct);
        return new FlagDto(flag.Id, flag.UserName, flag.Comment, flag.At, flag.Resolved);
    }

    public async Task ResolveFlagAsync(Actor actor, Guid flagId, CancellationToken ct = default)
    {
        RequireAgency(actor);
        var flag = await db.DtrFlags.FirstOrDefaultAsync(f => f.Id == flagId && f.AgencyId == actor.AgencyId, ct)
                   ?? throw new PortalException("Flag not found.", 404);
        flag.Resolved = true;
        flag.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Client comments for the agency to work through (agency only; the client already sees them on its own lines).</summary>
    public async Task<IReadOnlyList<ClientFlagDto>> ListFlagsAsync(Actor actor, Guid? clientId, bool includeResolved, CancellationToken ct = default)
    {
        RequireAgency(actor);
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        var flags = await db.DtrFlags.Where(f => f.ClientId == client.Id && (includeResolved || !f.Resolved)).OrderByDescending(f => f.At).Take(500).ToListAsync(ct);

        var recordIds = flags.Select(f => f.DtrRecordId).Distinct().ToList();
        var records = await db.DtrRecords.Where(r => recordIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
        var guardIds = records.Values.Select(r => r.GuardId).Distinct().ToList();
        var siteIds = records.Values.Select(r => r.SiteId).Distinct().ToList();
        var guards = await db.Guards.Where(g => guardIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.FullName, ct);
        var sites = await db.Sites.Where(s => siteIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);

        return flags.Where(f => records.ContainsKey(f.DtrRecordId)).Select(f =>
        {
            var r = records[f.DtrRecordId];
            return new ClientFlagDto(f.Id, r.Id, r.WorkDate, guards.GetValueOrDefault(r.GuardId, "—"), sites.GetValueOrDefault(r.SiteId, "—"), f.UserName, f.Comment, f.At, f.Resolved);
        }).ToList();
    }

    // ---- helpers -------------------------------------------------------------------------------------------------

    private async Task<List<DtrRecord>> PendingAsync(Guid clientId, VerifyPeriodRequest request, CancellationToken ct)
    {
        var q = db.DtrRecords.Include(r => r.Anomalies)
            .Where(r => r.ClientId == clientId && r.WorkDate >= request.From && r.WorkDate <= request.To && r.Status == DtrStatus.Pending);
        if (request.SiteId is { } siteId)
            q = q.Where(r => r.SiteId == siteId);
        return await q.ToListAsync(ct);
    }

    private async Task<IReadOnlyList<BlockingRecord>> BlockersAsync(List<DtrRecord> records, CancellationToken ct)
    {
        var blocking = records.Where(r => r.Anomalies.Any(a => AnomalyDetector.IsBlocking(a.Type))).ToList();
        var guardIds = blocking.Select(r => r.GuardId).Distinct().ToList();
        var guards = await db.Guards.Where(g => guardIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.FullName, ct);
        return blocking.SelectMany(r => r.Anomalies.Where(a => AnomalyDetector.IsBlocking(a.Type))
                .Select(a => new BlockingRecord(r.Id, r.WorkDate, guards.GetValueOrDefault(r.GuardId, "—"), a.Type)))
            .OrderBy(b => b.WorkDate).ToList();
    }

    private async Task<DtrPeriod> LoadAsync(Actor actor, Guid periodId, CancellationToken ct)
    {
        var period = await db.DtrPeriods.FirstOrDefaultAsync(p => p.Id == periodId && p.AgencyId == actor.AgencyId, ct)
                     ?? throw new PortalException("Period not found.", 404);
        if (!actor.IsAgency && period.ClientId != actor.ClientId)
            throw new PortalException("Period not found.", 404);
        return period;
    }

    private static PeriodDto Map(DtrPeriod p) => new(p.Id, p.ClientId, p.SiteId, p.From, p.To, p.Status, p.VerifiedBy, p.VerifiedAt, p.SignedOffBy, p.SignedOffAt);

    private static void RequireAgency(Actor actor)
    {
        if (!actor.IsAgency)
            throw new PortalException("Agency access required.", 403);
    }
}
