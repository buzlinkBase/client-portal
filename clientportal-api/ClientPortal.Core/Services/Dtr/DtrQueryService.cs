using System.Globalization;
using System.Text;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services.Dtr;

public interface IDtrQueryService
{
    Task<DtrPage> ListAsync(Actor actor, DtrQuery query, CancellationToken ct = default);
    Task<IReadOnlyList<HeadcountRow>> HeadcountAsync(Actor actor, DtrQuery query, CancellationToken ct = default);
    Task<string> ExportCsvAsync(Actor actor, DtrQuery query, CancellationToken ct = default);
    Task<IReadOnlyList<PunchDto>> PunchesAsync(Actor actor, Guid recordId, CancellationToken ct = default);
}

/// <summary>Who may read a client's attendance (time logs and the live dashboard), and which of its sites.</summary>
public static class TimeLogScope
{
    /// <summary>The client being read, and the sites the caller is limited to (null = all sites of the client).</summary>
    public static async Task<(Guid ClientId, List<Guid>? AllowedSites)> ResolveAsync(IPortalDb db, Actor actor, Guid? requestedClient, string permission, CancellationToken ct)
    {
        var client = await ClientScope.ResolveAsync(db, actor, requestedClient, ct);
        ClientScope.Require(actor, permission);

        var enabled = await db.ModuleSwitches.AnyAsync(m => m.ClientId == client.Id && m.Module == PortalModule.TimeLogs && m.Enabled, ct);
        if (!enabled && !actor.IsAgency)
            throw new PortalException("Time logs are not enabled for your company.", 403);

        if (actor.IsAgency || actor.IsClientAdmin)
            return (client.Id, null);
        var mine = await db.UserSites.Where(a => a.UserId == actor.UserId).Select(a => a.SiteId).ToListAsync(ct);
        return (client.Id, mine);
    }
}

/// <summary>Read side of time logs. Every query is scoped to the caller's client and, for non-admin client users, to their assigned sites.</summary>
public sealed class DtrQueryService(IPortalDb db) : IDtrQueryService
{
    public const int MaxRangeDays = 93;

    public async Task<DtrPage> ListAsync(Actor actor, DtrQuery query, CancellationToken ct = default)
    {
        var scoped = await ScopedAsync(actor, query, Permissions.TimeLogsView, ct);
        var total = await scoped.CountAsync(ct);

        var sums = await scoped.GroupBy(_ => 1).Select(g => new
        {
            Regular = g.Sum(r => r.RegularHours), Overtime = g.Sum(r => r.OvertimeHours),
            NightDiff = g.Sum(r => r.NightDiffHours), Holiday = g.Sum(r => r.HolidayHours),
        }).FirstOrDefaultAsync(ct);
        var anomalies = await scoped.SelectMany(r => r.Anomalies).CountAsync(ct);

        var pageSize = Math.Clamp(query.PageSize, 1, 200);
        var page = Math.Max(1, query.Page);
        var records = await scoped.Include(r => r.Anomalies)
            .OrderBy(r => r.WorkDate).ThenBy(r => r.SiteId).ThenBy(r => r.PostId).ThenBy(r => r.ShiftName).ThenBy(r => r.TimeIn)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);

        var rows = await MapAsync(records, ct);
        return new DtrPage(rows, total,
            new DtrTotals(sums?.Regular ?? 0, sums?.Overtime ?? 0, sums?.NightDiff ?? 0, sums?.Holiday ?? 0, total, anomalies));
    }

    public async Task<IReadOnlyList<HeadcountRow>> HeadcountAsync(Actor actor, DtrQuery query, CancellationToken ct = default)
    {
        var (clientId, allowedSites) = await ResolveScopeAsync(actor, query.ClientId, Permissions.TimeLogsView, ct);
        ValidateRange(query);

        var shifts = db.ScheduledShifts.Where(s => s.ClientId == clientId && s.WorkDate >= query.From && s.WorkDate <= query.To);
        var worked = db.DtrRecords.Where(r => r.ClientId == clientId && r.WorkDate >= query.From && r.WorkDate <= query.To && r.TimeIn != null);
        if (allowedSites is not null)
        {
            shifts = shifts.Where(s => allowedSites.Contains(s.SiteId));
            worked = worked.Where(r => allowedSites.Contains(r.SiteId));
        }
        if (query.SiteId is { } siteId)
        {
            shifts = shifts.Where(s => s.SiteId == siteId);
            worked = worked.Where(r => r.SiteId == siteId);
        }

        var scheduled = await shifts.ToListAsync(ct);
        var actual = await worked.GroupBy(r => new { r.PostId, r.WorkDate, r.ShiftName }).Select(g => new { g.Key.PostId, g.Key.WorkDate, g.Key.ShiftName, Count = g.Select(x => x.GuardId).Distinct().Count() }).ToListAsync(ct);

        var postIds = scheduled.Select(s => s.PostId).Union(actual.Select(a => a.PostId)).Distinct().ToList();
        var posts = await db.Posts.Where(p => postIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var siteIds = posts.Values.Select(p => p.SiteId).Distinct().ToList();
        var sites = await db.Sites.Where(s => siteIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);

        // Union of what was scheduled and what actually happened: a post worked without a schedule shows as "over".
        var keys = scheduled.Select(s => (s.PostId, s.WorkDate, s.ShiftName)).Union(actual.Select(a => (a.PostId, a.WorkDate, a.ShiftName))).Distinct();
        var rows = new List<HeadcountRow>();
        foreach (var (postId, date, shift) in keys)
        {
            if (!posts.TryGetValue(postId, out var post) || !sites.TryGetValue(post.SiteId, out var site))
                continue;
            if (query.PostId is { } only && only != postId)
                continue;
            var required = scheduled.FirstOrDefault(s => s.PostId == postId && s.WorkDate == date && s.ShiftName == shift)?.RequiredHeadcount ?? 0;
            var count = actual.FirstOrDefault(a => a.PostId == postId && a.WorkDate == date && a.ShiftName == shift)?.Count ?? 0;
            var status = count < required ? StaffingStatus.Short : count > required ? StaffingStatus.Over : StaffingStatus.Ok;
            rows.Add(new HeadcountRow(date, site.Id, site.Name, post.Id, post.Name, shift, required, count, status));
        }
        return rows.OrderBy(r => r.WorkDate).ThenBy(r => r.SiteName).ThenBy(r => r.PostName).ThenBy(r => r.ShiftName).ToList();
    }

    public async Task<string> ExportCsvAsync(Actor actor, DtrQuery query, CancellationToken ct = default)
    {
        var scoped = await ScopedAsync(actor, query, Permissions.TimeLogsExport, ct);
        var records = await scoped.Include(r => r.Punches).Include(r => r.Anomalies).OrderBy(r => r.WorkDate).ThenBy(r => r.SiteId).ThenBy(r => r.PostId).ToListAsync(ct);
        var rows = await MapAsync(records, ct);

        var sb = new StringBuilder();
        sb.AppendLine("Date,Site,Post,Guard,Shift,Time in,Time out,Break (min),Late (min),Undertime (min),Regular,Overtime,Night diff,Holiday,Status,Anomalies,Raw punches");
        foreach (var (row, record) in rows.Zip(records))
        {
            var punches = string.Join(" | ", record.Punches.OrderBy(p => p.At).Select(p => $"{p.Kind} {p.At:yyyy-MM-dd HH:mm:ss}"));
            var flags = string.Join("; ", row.Anomalies.Select(a => a.Type.ToString()));
            sb.AppendLine(string.Join(',', new[]
            {
                row.WorkDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Csv(row.SiteName), Csv(row.PostName), Csv(row.GuardName), Csv(row.ShiftName),
                row.TimeIn?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "", row.TimeOut?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "",
                row.BreakMinutes.ToString(CultureInfo.InvariantCulture), row.LateMinutes.ToString(CultureInfo.InvariantCulture), row.UndertimeMinutes.ToString(CultureInfo.InvariantCulture),
                row.RegularHours.ToString(CultureInfo.InvariantCulture), row.OvertimeHours.ToString(CultureInfo.InvariantCulture),
                row.NightDiffHours.ToString(CultureInfo.InvariantCulture), row.HolidayHours.ToString(CultureInfo.InvariantCulture),
                row.Status.ToString(), Csv(flags), Csv(punches),
            }));
        }
        return sb.ToString();
    }

    public async Task<IReadOnlyList<PunchDto>> PunchesAsync(Actor actor, Guid recordId, CancellationToken ct = default)
    {
        var record = await db.DtrRecords.FirstOrDefaultAsync(r => r.Id == recordId && r.AgencyId == actor.AgencyId, ct)
                     ?? throw new PortalException("Record not found.", 404);
        // Reuses the scope rules: the caller must be allowed to see this record's client and site.
        var (clientId, allowedSites) = await ResolveScopeAsync(actor, actor.IsAgency ? record.ClientId : null, Permissions.TimeLogsView, ct);
        if (record.ClientId != clientId || (allowedSites is not null && !allowedSites.Contains(record.SiteId)))
            throw new PortalException("Record not found.", 404);
        return await db.DtrPunches.Where(p => p.DtrRecordId == recordId).OrderBy(p => p.At).Select(p => new PunchDto(p.At, p.Kind)).ToListAsync(ct);
    }

    // ---- scoping ---------------------------------------------------------------------------------------------------

    /// <summary>The records the caller may see, filtered by the query. Throws if the caller may not see time logs at all.</summary>
    private async Task<IQueryable<DtrRecord>> ScopedAsync(Actor actor, DtrQuery query, string permission, CancellationToken ct)
    {
        var (clientId, allowedSites) = await ResolveScopeAsync(actor, query.ClientId, permission, ct);
        ValidateRange(query);

        var q = db.DtrRecords.Where(r => r.ClientId == clientId && r.WorkDate >= query.From && r.WorkDate <= query.To);
        if (allowedSites is not null)
            q = q.Where(r => allowedSites.Contains(r.SiteId));
        if (query.SiteId is { } siteId)
            q = q.Where(r => r.SiteId == siteId);
        if (query.PostId is { } postId)
            q = q.Where(r => r.PostId == postId);
        if (!string.IsNullOrWhiteSpace(query.Shift))
            q = q.Where(r => r.ShiftName == query.Shift);
        if (!string.IsNullOrWhiteSpace(query.Guard))
        {
            var term = query.Guard.Trim();
            var guardIds = db.Guards.Where(g => g.ClientId == clientId && (g.FullName.Contains(term) || g.Code.Contains(term))).Select(g => g.Id);
            q = q.Where(r => guardIds.Contains(r.GuardId));
        }
        return q;
    }

    private Task<(Guid ClientId, List<Guid>? AllowedSites)> ResolveScopeAsync(Actor actor, Guid? requestedClient, string permission, CancellationToken ct) =>
        TimeLogScope.ResolveAsync(db, actor, requestedClient, permission, ct);

    private static void ValidateRange(DtrQuery query)
    {
        if (query.To < query.From)
            throw new PortalException("The end date is before the start date.");
        if (query.To.DayNumber - query.From.DayNumber > MaxRangeDays)
            throw new PortalException($"Choose a range of at most {MaxRangeDays} days.");
    }

    private async Task<IReadOnlyList<DtrRowDto>> MapAsync(List<DtrRecord> records, CancellationToken ct)
    {
        var siteIds = records.Select(r => r.SiteId).Distinct().ToList();
        var postIds = records.Select(r => r.PostId).Distinct().ToList();
        var guardIds = records.Select(r => r.GuardId).Distinct().ToList();
        var recordIds = records.Select(r => r.Id).ToList();
        var sites = await db.Sites.Where(s => siteIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var posts = await db.Posts.Where(p => postIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var guards = await db.Guards.Where(g => guardIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.FullName, ct);
        var flags = await db.DtrFlags.Where(f => recordIds.Contains(f.DtrRecordId)).OrderBy(f => f.At).ToListAsync(ct);

        return records.Select(r => new DtrRowDto(
            r.Id, r.WorkDate, r.SiteId, sites.GetValueOrDefault(r.SiteId, "—"), r.PostId, posts.GetValueOrDefault(r.PostId, "—"),
            r.GuardId, guards.GetValueOrDefault(r.GuardId, "—"), r.ShiftName, r.TimeIn, r.TimeOut, r.BreakMinutes, r.LateMinutes, r.UndertimeMinutes,
            r.RegularHours, r.OvertimeHours, r.NightDiffHours, r.HolidayHours, r.Status,
            r.Anomalies.Select(a => new AnomalyDto(a.Type, a.Detail, AnomalyDetector.IsBlocking(a.Type))).ToList(),
            flags.Where(f => f.DtrRecordId == r.Id).Select(f => new FlagDto(f.Id, f.UserName, f.Comment, f.At, f.Resolved)).ToList(),
            r.DayType, r.Absent, r.LeaveHours, r.LeaveType, r.DeploymentRole, r.EventTag)).ToList();
    }

    private static string Csv(string value)
    {
        // A cell starting with = + - @ is run as a formula by Excel; a leading apostrophe keeps names and notes inert.
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@')
            value = "'" + value;
        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }
}
