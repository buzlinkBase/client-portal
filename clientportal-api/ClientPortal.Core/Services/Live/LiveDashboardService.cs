using System.Net;
using System.Text;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Security;
using ClientPortal.Core.Services.Common;
using ClientPortal.Core.Services.Dtr;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClientPortal.Core.Services.Live;

public sealed record LiveQuery(Guid? ClientId, Guid? SiteId, Guid? PostId);

public sealed record LiveTilesDto(int Required, int Present, int OnDuty, int Late, int Undertime, int NotYetIn, int Absent, int Short, decimal? FillRate);

public sealed record LiveGuardDto(Guid GuardId, string GuardName, string? Role, GuardLiveStatus Status, DateTime In, DateTime? Out, int LateMinutes, int UndertimeMinutes);

public sealed record LiveShiftDto(
    Guid ShiftId, Guid SiteId, string SiteName, Guid PostId, string PostName, string? Position, string ShiftName, DateOnly WorkDate, DateTime? Start, DateTime? End,
    ShiftPhase Phase, int Required, int Present, int OnDuty, int Late, int Undertime, int NotYetIn, int Absent, int Short, IReadOnlyList<LiveGuardDto> Guards);

public sealed record LiveSiteShiftDto(Guid SiteId, string SiteName, string ShiftName, int Required, int Present, int OnDuty, int Short);

public sealed record LiveMissingDto(Guid GuardId, string GuardName, Guid PostId, string PostName, string SiteName, string Role, bool Absent);

public sealed record LivePunchDto(Guid Id, DateTime At, string GuardName, string SiteName, string? PostName, string Source, string? Device);

/// <summary>A guard deployed to a post that has no shift planned for the day: on a rest day.</summary>
public sealed record LiveRestDayDto(Guid GuardId, string GuardName, Guid PostId, string PostName, string SiteName, string Role);

public sealed record LiveTodayDto(
    Guid ClientId, DateOnly Date, DateTime AsOf, bool HasPlan, LiveTilesDto Tiles, IReadOnlyList<LiveSiteShiftDto> BySiteShift, IReadOnlyList<LiveShiftDto> Shifts,
    IReadOnlyList<LiveMissingDto> Missing, IReadOnlyList<LivePunchDto> Log, IReadOnlyList<LiveRestDayDto> RestDay);

public sealed record TrendPointDto(
    DateOnly Date, int Required, int Present, int Absent, int Late, decimal UndertimeHours, decimal OvertimeHours, decimal? AttendanceRate, bool FromTimeLogs);

public sealed record LiveTrendsDto(Guid ClientId, int Days, IReadOnlyList<TrendPointDto> Points);

public sealed record AgencyClientLiveDto(Guid ClientId, string ClientName, LiveTilesDto Tiles, int Uncovered);

public sealed record UncoveredShiftDto(
    Guid ClientId, string ClientName, Guid ShiftId, string SiteName, string PostName, string ShiftName, DateTime? Start, int Required, int Present, int Short);

public sealed record AgencyLiveDto(DateTime AsOf, LiveTilesDto Tiles, IReadOnlyList<AgencyClientLiveDto> Clients, IReadOnlyList<UncoveredShiftDto> Uncovered);

public sealed record CoverageAlertSettingsDto(string Emails);

public interface ILiveDashboardService
{
    /// <summary>A client's attendance right now: tiles, required vs on duty per site and shift, each shift's people, who is missing, the latest punches.</summary>
    Task<LiveTodayDto> TodayAsync(Actor actor, LiveQuery query, CancellationToken ct = default);

    /// <summary>Daily attendance over the last 7, 30 or 90 days: from verified time logs where there are any, else from live punches.</summary>
    Task<LiveTrendsDto> TrendsAsync(Actor actor, LiveQuery query, int days, CancellationToken ct = default);

    /// <summary>Agency staff: every client's attendance right now and the posts not covered.</summary>
    Task<AgencyLiveDto> AgencyAsync(Actor actor, CancellationToken ct = default);

    Task<CoverageAlertSettingsDto> GetAlertSettingsAsync(Actor actor, CancellationToken ct = default);
    Task<CoverageAlertSettingsDto> SaveAlertSettingsAsync(Actor actor, CoverageAlertSettingsDto request, CancellationToken ct = default);

    /// <summary>
    /// Alerts each shift that has been short for <see cref="PortalSettings.UncoveredAlertMinutes"/>, once: a bell notice for the client and an
    /// email to the agency's operations addresses. Also drops live punches past their retention. Run by a background worker; returns the alerts.
    /// </summary>
    Task<int> RunCoverageAlertsAsync(CancellationToken ct = default);
}

/// <summary>The live attendance dashboard (client and agency), built on <see cref="LiveStatusEngine"/>.</summary>
public sealed class LiveDashboardService(IPortalDb db, INotificationService notifications, IEmailSender email, IOptions<PortalSettings> options, TimeProvider clock)
    : ILiveDashboardService
{
    private const int LogSize = 50;
    private static readonly TimeSpan PhilippineOffset = TimeSpan.FromHours(8);
    private static readonly int[] TrendDays = [7, 30, 90];

    private LiveRules Rules => new(options.Value.LateGraceMinutes, options.Value.AbsentAfterMinutes);

    private DateTime LocalNow() => clock.GetUtcNow().UtcDateTime + PhilippineOffset;

    public async Task<LiveTodayDto> TodayAsync(Actor actor, LiveQuery query, CancellationToken ct = default)
    {
        var (clientId, allowedSites) = await TimeLogScope.ResolveAsync(db, actor, query.ClientId, Permissions.TimeLogsView, ct);
        var now = LocalNow();
        var data = await LoadAsync(actor.AgencyId, [clientId], now, ct);
        data = data.Scoped(allowedSites, query.SiteId, query.PostId);
        var snapshot = LiveStatusEngine.Default.Evaluate(data.Shifts, data.Assignments, data.Punches, now, Rules);
        var names = await NamesAsync(data, ct);

        var shifts = snapshot.Shifts.Select(s => ToDto(s, names)).OrderBy(s => s.SiteName).ThenBy(s => s.Start).ThenBy(s => s.PostName).ToList();
        var bySiteShift = snapshot.Shifts
            .GroupBy(s => (s.Shift.SiteId, s.Shift.ShiftName))
            .Select(g => new LiveSiteShiftDto(g.Key.SiteId, names.Site(g.Key.SiteId), g.Key.ShiftName, g.Sum(x => x.Shift.Required), g.Sum(x => x.Present),
                g.Sum(x => x.OnDuty), g.Sum(x => x.Short)))
            .OrderBy(r => r.SiteName).ThenBy(r => r.ShiftName).ToList();
        var missing = snapshot.Missing
            .Select(m => new LiveMissingDto(m.GuardId, names.Guard(m.GuardId), m.PostId, names.Post(m.PostId), names.SiteOfPost(m.PostId), m.Role, m.Absent))
            .OrderByDescending(m => m.Absent).ThenBy(m => m.SiteName).ThenBy(m => m.GuardName).ToList();
        var log = data.PunchRows.OrderByDescending(p => p.At).Take(LogSize)
            .Select(p => new LivePunchDto(p.Id, p.At, names.Guard(p.GuardId), names.Site(p.SiteId), p.PostId is { } id ? names.Post(id) : null, p.Source, p.Device))
            .ToList();

        var restDay = await RestDayAsync(actor.AgencyId, clientId, allowedSites, query, data, DateOnly.FromDateTime(now), ct);

        return new LiveTodayDto(clientId, DateOnly.FromDateTime(now), now, data.Shifts.Count > 0, Tiles(snapshot), bySiteShift, shifts, missing, log, restDay);
    }

    /// <summary>
    /// Guards whose deployment is in force today but whose post has no shift planned today (and who have not punched in anyway): off duty
    /// on a rest day. Posts with a shift are not here; a guard who does not show up there is in <c>Missing</c>.
    /// </summary>
    private async Task<IReadOnlyList<LiveRestDayDto>> RestDayAsync(
        Guid agencyId, Guid clientId, List<Guid>? allowedSites, LiveQuery query, LiveData data, DateOnly today, CancellationToken ct)
    {
        var scheduledPosts = data.Shifts.Where(s => s.WorkDate == today).Select(s => s.PostId).ToHashSet();
        var punched = data.PunchRows.Select(p => p.GuardId).ToHashSet();

        var deployments = db.PostAssignments
            .Where(a => a.AgencyId == agencyId && a.ClientId == clientId && a.From <= today && (a.To == null || a.To >= today));
        if (allowedSites is not null)
            deployments = deployments.Where(a => allowedSites.Contains(a.SiteId));
        if (query.SiteId is { } siteId)
            deployments = deployments.Where(a => a.SiteId == siteId);
        if (query.PostId is { } postId)
            deployments = deployments.Where(a => a.PostId == postId);

        var rows = (await deployments.Select(a => new { a.GuardId, a.PostId, a.SiteId, a.Role }).ToListAsync(ct))
            .Where(a => !scheduledPosts.Contains(a.PostId) && !punched.Contains(a.GuardId))
            .DistinctBy(a => a.GuardId)
            .ToList();
        if (rows.Count == 0)
            return [];

        var guardIds = rows.Select(r => r.GuardId).ToList();
        var postIds = rows.Select(r => r.PostId).ToList();
        var siteIds = rows.Select(r => r.SiteId).ToList();
        var guards = await db.Guards.Where(g => guardIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.FullName, ct);
        var posts = await db.Posts.Where(p => postIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var sites = await db.Sites.Where(s => siteIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);

        return rows
            .Select(r => new LiveRestDayDto(r.GuardId, guards.GetValueOrDefault(r.GuardId, "—"), r.PostId, posts.GetValueOrDefault(r.PostId, "—"),
                sites.GetValueOrDefault(r.SiteId, "—"), r.Role))
            .OrderBy(r => r.SiteName).ThenBy(r => r.GuardName).ToList();
    }

    public async Task<LiveTrendsDto> TrendsAsync(Actor actor, LiveQuery query, int days, CancellationToken ct = default)
    {
        if (!TrendDays.Contains(days))
            throw new PortalException("Choose 7, 30 or 90 days.");
        var (clientId, allowedSites) = await TimeLogScope.ResolveAsync(db, actor, query.ClientId, Permissions.TimeLogsView, ct);
        var today = DateOnly.FromDateTime(LocalNow());
        var from = today.AddDays(1 - days);

        var shifts = db.ScheduledShifts.Where(s => s.ClientId == clientId && s.WorkDate >= from && s.WorkDate <= today);
        var records = db.DtrRecords.Where(r => r.ClientId == clientId && r.WorkDate >= from && r.WorkDate <= today);
        var fromTime = from.ToDateTime(TimeOnly.MinValue);
        var punches = db.LivePunches.Where(p => p.ClientId == clientId && p.At >= fromTime);
        if (allowedSites is not null)
        {
            shifts = shifts.Where(s => allowedSites.Contains(s.SiteId));
            records = records.Where(r => allowedSites.Contains(r.SiteId));
            punches = punches.Where(p => allowedSites.Contains(p.SiteId));
        }
        if (query.SiteId is { } siteId)
        {
            shifts = shifts.Where(s => s.SiteId == siteId);
            records = records.Where(r => r.SiteId == siteId);
            punches = punches.Where(p => p.SiteId == siteId);
        }

        var required = (await shifts.Select(s => new { s.WorkDate, s.RequiredHeadcount }).ToListAsync(ct))
            .GroupBy(s => s.WorkDate).ToDictionary(g => g.Key, g => g.Sum(x => x.RequiredHeadcount));
        var logs = (await records.Select(r => new { r.WorkDate, r.GuardId, r.PostId, r.ShiftName, r.TimeIn, r.Absent, r.LateMinutes, r.UndertimeMinutes, r.OvertimeHours })
            .ToListAsync(ct)).GroupBy(r => r.WorkDate).ToDictionary(g => g.Key, g => g.ToList());
        var live = (await punches.Select(p => new { p.At, p.GuardId }).ToListAsync(ct))
            .GroupBy(p => DateOnly.FromDateTime(p.At)).ToDictionary(g => g.Key, g => g.Select(x => x.GuardId).Distinct().Count());

        var points = new List<TrendPointDto>();
        for (var day = from; day <= today; day = day.AddDays(1))
        {
            var need = required.GetValueOrDefault(day);
            if (logs.TryGetValue(day, out var rows))
            {
                var present = rows.Where(r => r.TimeIn != null && !r.Absent).Select(r => (r.GuardId, r.PostId, r.ShiftName)).Distinct().Count();
                points.Add(new TrendPointDto(day, need, present, rows.Count(r => r.Absent), rows.Count(r => r.LateMinutes > 0),
                    Math.Round(rows.Sum(r => r.UndertimeMinutes) / 60m, 2), Math.Round(rows.Sum(r => r.OvertimeHours), 2), Rate(present, need), true));
            }
            else
            {
                var present = live.GetValueOrDefault(day);
                points.Add(new TrendPointDto(day, need, present, 0, 0, 0, 0, Rate(present, need), false));
            }
        }
        return new LiveTrendsDto(clientId, days, points);
    }

    public async Task<AgencyLiveDto> AgencyAsync(Actor actor, CancellationToken ct = default)
    {
        AgencyGuard.RequireAgency(actor, AgencyPermissions.OperationsView);
        var now = LocalNow();
        var clients = await db.Clients.Where(c => c.AgencyId == actor.AgencyId).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var data = await LoadAsync(actor.AgencyId, clients.Keys.ToList(), now, ct);
        var snapshot = LiveStatusEngine.Default.Evaluate(data.Shifts, data.Assignments, data.Punches, now, Rules);
        var names = await NamesAsync(data, ct);

        var perClient = snapshot.Shifts.GroupBy(s => s.Shift.ClientId)
            .Select(g => new AgencyClientLiveDto(g.Key, clients.GetValueOrDefault(g.Key, "—"), Tiles(new LiveSnapshot(g.ToList(), snapshot.Missing.Where(m => names.ClientOfPost(m.PostId) == g.Key).ToList())),
                g.Count(s => s.Uncovered)))
            .OrderByDescending(c => c.Uncovered).ThenBy(c => c.ClientName).ToList();
        var uncovered = snapshot.Shifts.Where(s => s.Uncovered)
            .Select(s => new UncoveredShiftDto(s.Shift.ClientId, clients.GetValueOrDefault(s.Shift.ClientId, "—"), s.Shift.ShiftId, names.Site(s.Shift.SiteId),
                names.Post(s.Shift.PostId), s.Shift.ShiftName, s.Shift.Start, s.Shift.Required, s.Present, s.Short))
            .OrderByDescending(s => s.Short).ThenBy(s => s.Start).ToList();
        return new AgencyLiveDto(now, Tiles(snapshot), perClient, uncovered);
    }

    public async Task<CoverageAlertSettingsDto> GetAlertSettingsAsync(Actor actor, CancellationToken ct = default)
    {
        AgencyGuard.RequireAgency(actor, AgencyPermissions.OperationsView);
        var row = await db.AgencySettings.FirstOrDefaultAsync(s => s.AgencyId == actor.AgencyId, ct);
        return new CoverageAlertSettingsDto(row?.CoverageAlertEmails ?? string.Empty);
    }

    public async Task<CoverageAlertSettingsDto> SaveAlertSettingsAsync(Actor actor, CoverageAlertSettingsDto request, CancellationToken ct = default)
    {
        AgencyGuard.RequireAgency(actor, AgencyPermissions.OperationsManage);
        var emails = EmailList.Split(request.Emails);
        if (emails.Any(e => !e.Contains('@') || e.Length > 254) || emails.Count > 10)
            throw new PortalException("Enter up to 10 valid email addresses, separated by commas.");

        var now = clock.GetUtcNow().UtcDateTime;
        var row = await db.AgencySettings.FirstOrDefaultAsync(s => s.AgencyId == actor.AgencyId, ct);
        if (row is null)
        {
            row = new AgencySetting { AgencyId = actor.AgencyId, CreatedAt = now };
            db.AgencySettings.Add(row);
        }
        row.CoverageAlertEmails = string.Join(",", emails);
        row.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return new CoverageAlertSettingsDto(row.CoverageAlertEmails);
    }

    public async Task<int> RunCoverageAlertsAsync(CancellationToken ct = default)
    {
        var now = LocalNow();
        var utc = clock.GetUtcNow().UtcDateTime;
        var cutoff = now.AddMinutes(-options.Value.UncoveredAlertMinutes);
        var due = await db.ScheduledShifts
            .Where(s => s.AlertedAt == null && s.StartAt != null && s.StartAt <= cutoff && s.EndAt != null && s.EndAt > now && s.RequiredHeadcount > 0)
            .ToListAsync(ct);

        var alerted = 0;
        foreach (var agency in due.GroupBy(s => s.AgencyId))
        {
            var data = await LoadAsync(agency.Key, agency.Select(s => s.ClientId).Distinct().ToList(), now, ct);
            var snapshot = LiveStatusEngine.Default.Evaluate(data.Shifts, data.Assignments, data.Punches, now, Rules);
            var dueIds = agency.Select(s => s.Id).ToHashSet();
            var shortNow = snapshot.Shifts.Where(s => dueIds.Contains(s.Shift.ShiftId) && s.Short > 0).ToList();
            var names = await NamesAsync(data, ct);

            foreach (var s in shortNow)
            {
                var title = $"{names.Post(s.Shift.PostId)} ({s.Shift.ShiftName}) is short {s.Short} of {s.Shift.Required}";
                var body = $"{names.Site(s.Shift.SiteId)}: {s.Present} of {s.Shift.Required} clocked in since {s.Shift.Start:h:mm tt}.";
                await notifications.NotifyClientAsync(agency.Key, s.Shift.ClientId, "coverage", title, body, "/", Permissions.TimeLogsView, s.Shift.ShiftId, ct);
            }

            var setting = await db.AgencySettings.FirstOrDefaultAsync(x => x.AgencyId == agency.Key, ct);
            var recipients = EmailList.Split(setting?.CoverageAlertEmails ?? string.Empty);
            if (shortNow.Count > 0 && recipients.Count > 0)
            {
                var clients = await db.Clients.Where(c => c.AgencyId == agency.Key).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
                var digest = Digest(shortNow, names, clients);
                try
                {
                    foreach (var to in recipients)
                        await email.SendAsync(to, $"Posts not covered: {shortNow.Count} shift(s) short", digest, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // The bell notices went out; the email is not retried, since the next one would be about a different moment.
                    _ = ex;
                }
            }

            // Judged once: a shift that was covered at its alert time is not alerted later either (the dashboard still shows it).
            foreach (var shift in agency)
                shift.AlertedAt = utc;
            alerted += shortNow.Count;
        }

        var keepFrom = now.AddDays(-LivePunch.RetentionDays);
        db.LivePunches.RemoveRange(await db.LivePunches.Where(p => p.At < keepFrom).Take(5000).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        return alerted;
    }

    // ---- loading -------------------------------------------------------------------------------------------------

    private sealed record LiveData(
        IReadOnlyList<ShiftInput> Shifts, IReadOnlyList<AssignmentInput> Assignments, IReadOnlyList<PunchInput> Punches, IReadOnlyList<LivePunch> PunchRows)
    {
        public LiveData Scoped(List<Guid>? allowedSites, Guid? siteId, Guid? postId)
        {
            bool Site(Guid id) => (allowedSites is null || allowedSites.Contains(id)) && (siteId is null || siteId == id);
            var shifts = Shifts.Where(s => Site(s.SiteId) && (postId is null || s.PostId == postId)).ToList();
            var posts = shifts.Select(s => s.PostId).ToHashSet();
            var rows = PunchRows.Where(p => Site(p.SiteId) && (postId is null || p.PostId == postId)).ToList();
            return new LiveData(shifts, Assignments.Where(a => posts.Contains(a.PostId)).ToList(),
                rows.Select(p => new PunchInput(p.SiteId, p.PostId, p.GuardId, p.At)).ToList(), rows);
        }
    }

    /// <summary>
    /// Today's shifts (and last night's still running), the deployments in force, and the punches since yesterday noon, for some clients.
    /// </summary>
    private async Task<LiveData> LoadAsync(Guid agencyId, IReadOnlyCollection<Guid> clientIds, DateTime now, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(now);
        var yesterday = today.AddDays(-1);
        var shifts = (await db.ScheduledShifts
                .Where(s => s.AgencyId == agencyId && clientIds.Contains(s.ClientId) && s.WorkDate >= yesterday && s.WorkDate <= today)
                .ToListAsync(ct))
            .Where(s => s.WorkDate == today || (s.EndAt is { } end && end > now))
            .Select(s => new ShiftInput(s.Id, s.ClientId, s.SiteId, s.PostId, s.ShiftName, s.WorkDate, s.StartAt, s.EndAt, s.RequiredHeadcount))
            .ToList();
        var assignments = await db.PostAssignments
            .Where(a => a.AgencyId == agencyId && clientIds.Contains(a.ClientId) && a.From <= today && (a.To == null || a.To >= yesterday))
            .Select(a => new AssignmentInput(a.PostId, a.GuardId, a.Role, a.From, a.To))
            .ToListAsync(ct);
        var since = yesterday.ToDateTime(new TimeOnly(12, 0));
        var punches = await db.LivePunches.Where(p => p.AgencyId == agencyId && clientIds.Contains(p.ClientId) && p.At >= since).ToListAsync(ct);
        return new LiveData(shifts, assignments, punches.Select(p => new PunchInput(p.SiteId, p.PostId, p.GuardId, p.At)).ToList(), punches);
    }

    private sealed class Names(
        IReadOnlyDictionary<Guid, string> guards, IReadOnlyDictionary<Guid, string> sites, IReadOnlyDictionary<Guid, Post> posts)
    {
        public string Guard(Guid id) => guards.GetValueOrDefault(id, "—");
        public string Site(Guid id) => sites.GetValueOrDefault(id, "—");
        public string Post(Guid id) => posts.TryGetValue(id, out var p) ? p.Name : "—";
        public string? Position(Guid id) => posts.TryGetValue(id, out var p) ? p.Position : null;
        public string SiteOfPost(Guid id) => posts.TryGetValue(id, out var p) ? Site(p.SiteId) : "—";
        public Guid? ClientOfPost(Guid id) => posts.TryGetValue(id, out var p) ? p.ClientId : null;
    }

    private async Task<Names> NamesAsync(LiveData data, CancellationToken ct)
    {
        var guardIds = data.PunchRows.Select(p => p.GuardId).Concat(data.Assignments.Select(a => a.GuardId)).Distinct().ToList();
        var postIds = data.Shifts.Select(s => s.PostId).Concat(data.PunchRows.Where(p => p.PostId != null).Select(p => p.PostId!.Value))
            .Concat(data.Assignments.Select(a => a.PostId)).Distinct().ToList();
        var posts = await db.Posts.Where(p => postIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var siteIds = data.Shifts.Select(s => s.SiteId).Concat(data.PunchRows.Select(p => p.SiteId)).Concat(posts.Values.Select(p => p.SiteId)).Distinct().ToList();
        return new Names(
            await db.Guards.Where(g => guardIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.FullName, ct),
            await db.Sites.Where(s => siteIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct),
            posts);
    }

    // ---- shaping -------------------------------------------------------------------------------------------------

    private static LiveShiftDto ToDto(ShiftLive s, Names names) => new(
        s.Shift.ShiftId, s.Shift.SiteId, names.Site(s.Shift.SiteId), s.Shift.PostId, names.Post(s.Shift.PostId), names.Position(s.Shift.PostId), s.Shift.ShiftName,
        s.Shift.WorkDate, s.Shift.Start, s.Shift.End, s.Phase, s.Shift.Required, s.Present, s.OnDuty, s.Late, s.Undertime, s.NotYetIn, s.Absent, s.Short,
        s.Guards.Select(g => new LiveGuardDto(g.GuardId, names.Guard(g.GuardId), g.Role, g.Status, g.In, g.Out, g.LateMinutes, g.UndertimeMinutes)).ToList());

    /// <summary>
    /// Totals over the shifts. The fill rate counts only shifts that have started, and nobody beyond a shift's requirement (an extra guard
    /// at one post does not make up for an empty one).
    /// </summary>
    public static LiveTilesDto Tiles(LiveSnapshot snapshot)
    {
        var started = snapshot.Shifts.Where(s => s.Phase != ShiftPhase.Upcoming).ToList();
        var need = started.Sum(s => s.Shift.Required);
        decimal? fill = need > 0 ? Math.Round((decimal)started.Sum(s => Math.Min(s.Present, s.Shift.Required)) / need, 4) : null;
        return new LiveTilesDto(snapshot.Shifts.Sum(s => s.Shift.Required), snapshot.Shifts.Sum(s => s.Present), snapshot.Shifts.Sum(s => s.OnDuty),
            snapshot.Shifts.Sum(s => s.Late), snapshot.Shifts.Sum(s => s.Undertime), snapshot.Shifts.Sum(s => s.NotYetIn), snapshot.Shifts.Sum(s => s.Absent),
            snapshot.Shifts.Sum(s => s.Short), fill);
    }

    private static decimal? Rate(int present, int required) => required > 0 ? Math.Round(Math.Min(present, required) / (decimal)required, 4) : null;

    private static string Digest(IReadOnlyList<ShiftLive> shifts, Names names, IReadOnlyDictionary<Guid, string> clients)
    {
        var sb = new StringBuilder("<p>These shifts are still short of people:</p><table cellpadding=\"6\" style=\"border-collapse:collapse\">");
        sb.Append("<tr><th align=\"left\">Client</th><th align=\"left\">Site</th><th align=\"left\">Post</th><th align=\"left\">Shift</th><th align=\"left\">Clocked in</th></tr>");
        foreach (var s in shifts.OrderBy(s => s.Shift.Start))
        {
            sb.Append("<tr><td>").Append(WebUtility.HtmlEncode(clients.GetValueOrDefault(s.Shift.ClientId, "—"))).Append("</td><td>")
                .Append(WebUtility.HtmlEncode(names.Site(s.Shift.SiteId))).Append("</td><td>").Append(WebUtility.HtmlEncode(names.Post(s.Shift.PostId)))
                .Append("</td><td>").Append(WebUtility.HtmlEncode($"{s.Shift.ShiftName} {s.Shift.Start:h:mm tt}")).Append("</td><td>")
                .Append(s.Present).Append(" of ").Append(s.Shift.Required).Append("</td></tr>");
        }
        return sb.Append("</table>").ToString();
    }
}
