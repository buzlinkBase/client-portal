namespace ClientPortal.Core.Services.Live;

/// <summary>A shift a post needs. <see cref="Start"/>/<see cref="End"/> are local times; null for posts without fixed hours.</summary>
public sealed record ShiftInput(Guid ShiftId, Guid ClientId, Guid SiteId, Guid PostId, string ShiftName, DateOnly WorkDate, DateTime? Start, DateTime? End, int Required);

public sealed record AssignmentInput(Guid PostId, Guid GuardId, string Role, DateOnly From, DateOnly? To);

/// <summary>A punch. <see cref="PostId"/> null means the source only knew the site.</summary>
public sealed record PunchInput(Guid SiteId, Guid? PostId, Guid GuardId, DateTime At);

public sealed record LiveRules(int LateGraceMinutes = 15, int AbsentAfterMinutes = 120);

public enum ShiftPhase
{
    Upcoming = 0,
    InProgress = 1,
    Ended = 2,
}

public enum GuardLiveStatus
{
    /// <summary>Clocked in and still on the post.</summary>
    OnDuty = 0,

    /// <summary>Clocked in after the grace time and still on the post.</summary>
    Late = 1,

    /// <summary>Clocked out before the shift ended.</summary>
    Undertime = 2,

    /// <summary>Clocked in and out.</summary>
    OffDuty = 3,
}

/// <summary>A guard who clocked in for a shift: when, and how it went.</summary>
public sealed record GuardLive(Guid GuardId, string? Role, GuardLiveStatus Status, DateTime In, DateTime? Out, int LateMinutes, int UndertimeMinutes, bool Assigned);

/// <summary>
/// One shift right now. <see cref="Short"/> is how many are missing once the grace time has passed; until people count as absent they
/// show as <see cref="NotYetIn"/>, after that as <see cref="Absent"/>.
/// </summary>
public sealed record ShiftLive(
    ShiftInput Shift, ShiftPhase Phase, int Present, int OnDuty, int Late, int Undertime, int NotYetIn, int Absent, int Short, IReadOnlyList<GuardLive> Guards)
{
    public bool Uncovered => Phase == ShiftPhase.InProgress && Short > 0;
}

/// <summary>Deployed guards with no punch at their post on the day.</summary>
public sealed record MissingGuard(Guid PostId, DateOnly WorkDate, Guid GuardId, string Role, bool Absent);

public sealed record LiveSnapshot(IReadOnlyList<ShiftLive> Shifts, IReadOnlyList<MissingGuard> Missing);

/// <summary>Decides the status of a guard who clocked in (Chain of Responsibility: the first rule that applies wins).</summary>
public interface IGuardStatusRule
{
    GuardLiveStatus? Classify(GuardSession session, ShiftInput shift, LiveRules rules);
}

public sealed record GuardSession(Guid GuardId, Guid SiteId, Guid? PostId, DateTime In, DateTime? Out);

public sealed class UndertimeRule : IGuardStatusRule
{
    public GuardLiveStatus? Classify(GuardSession s, ShiftInput shift, LiveRules rules) =>
        s.Out is { } o && shift.End is { } end && o < end.AddMinutes(-rules.LateGraceMinutes) ? GuardLiveStatus.Undertime : null;
}

public sealed class OffDutyRule : IGuardStatusRule
{
    public GuardLiveStatus? Classify(GuardSession s, ShiftInput shift, LiveRules rules) => s.Out is not null ? GuardLiveStatus.OffDuty : null;
}

public sealed class LateRule : IGuardStatusRule
{
    public GuardLiveStatus? Classify(GuardSession s, ShiftInput shift, LiveRules rules) =>
        shift.Start is { } start && s.In > start.AddMinutes(rules.LateGraceMinutes) ? GuardLiveStatus.Late : null;
}

public sealed class OnDutyRule : IGuardStatusRule
{
    public GuardLiveStatus? Classify(GuardSession s, ShiftInput shift, LiveRules rules) => GuardLiveStatus.OnDuty;
}

/// <summary>
/// Live attendance from the planned shifts, the deployments and the punches. Pure, so every rule is testable.
/// <list type="bullet">
/// <item>A guard's punches are matched to shifts in time order (see <see cref="Match"/>): a time-in at the shift of its post (else of its
/// site) whose start is nearest, then a time-out up to the shift's end plus <see cref="OutWindow"/>.</item>
/// <item>A post's deployed guards with no punch there on the day are listed as missing: not yet in until the absent time has passed.</item>
/// </list>
/// </summary>
public sealed class LiveStatusEngine(IReadOnlyList<IGuardStatusRule> rules)
{
    public static readonly TimeSpan MinOnDuty = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan MaxDrift = TimeSpan.FromHours(4);
    public static readonly TimeSpan OutWindow = TimeSpan.FromHours(2);

    public static LiveStatusEngine Default { get; } = new([new UndertimeRule(), new OffDutyRule(), new LateRule(), new OnDutyRule()]);

    public LiveSnapshot Evaluate(IReadOnlyList<ShiftInput> shifts, IReadOnlyList<AssignmentInput> assignments, IReadOnlyList<PunchInput> punches, DateTime now, LiveRules settings)
    {
        var claimed = shifts.ToDictionary(s => s.ShiftId, _ => new List<GuardSession>()); // shift id → sessions
        // Earliest first, so when site-only punches fill shifts, those who came first are placed first.
        foreach (var guard in punches.GroupBy(p => p.GuardId).OrderBy(g => g.Min(p => p.At)))
        {
            foreach (var (shift, session) in Match(guard.OrderBy(p => p.At).ToList(), shifts, claimed))
                claimed[shift.ShiftId].Add(session);
        }

        var assigned = assignments.ToLookup(a => a.PostId);
        var results = new List<ShiftLive>();
        foreach (var shift in shifts)
        {
            var phase = Phase(shift, now);
            var roles = assigned[shift.PostId].Where(a => Active(a, shift.WorkDate)).GroupBy(a => a.GuardId).ToDictionary(g => g.Key, g => g.First().Role);
            var guards = claimed[shift.ShiftId]
                .GroupBy(s => s.GuardId).Select(g => g.OrderBy(s => s.In).First())
                .Select(s => ToGuard(s, shift, settings, roles))
                .OrderBy(g => g.In)
                .ToList();

            var present = guards.Count;
            var missing = Math.Max(0, shift.Required - present);
            var started = shift.Start is { } start ? now >= start.AddMinutes(settings.LateGraceMinutes) : phase != ShiftPhase.Upcoming;
            var absentFrom = shift.Start?.AddMinutes(settings.AbsentAfterMinutes) ?? shift.WorkDate.AddDays(1).ToDateTime(TimeOnly.MinValue);
            var absent = phase == ShiftPhase.Ended || now >= absentFrom ? missing : 0;

            results.Add(new ShiftLive(shift, phase, present,
                guards.Count(g => g.Status is GuardLiveStatus.OnDuty or GuardLiveStatus.Late && phase != ShiftPhase.Ended),
                guards.Count(g => g.LateMinutes > 0),
                guards.Count(g => g.UndertimeMinutes > 0),
                missing - absent, absent, started ? missing : 0, guards));
        }

        return new LiveSnapshot(results, Missing(shifts, assignments, claimed, now, settings));
    }

    private GuardLive ToGuard(GuardSession s, ShiftInput shift, LiveRules settings, IReadOnlyDictionary<Guid, string> roles)
    {
        var status = rules.Select(r => r.Classify(s, shift, settings)).FirstOrDefault(x => x is not null) ?? GuardLiveStatus.OnDuty;
        var late = shift.Start is { } start && s.In > start.AddMinutes(settings.LateGraceMinutes) ? (int)(s.In - start).TotalMinutes : 0;
        var undertime = s.Out is { } o && shift.End is { } end && o < end.AddMinutes(-settings.LateGraceMinutes) ? (int)(end - o).TotalMinutes : 0;
        return new GuardLive(s.GuardId, roles.GetValueOrDefault(s.GuardId), status, s.In, s.Out, late, undertime, roles.ContainsKey(s.GuardId));
    }

    public static ShiftPhase Phase(ShiftInput shift, DateTime now)
    {
        var start = shift.Start ?? shift.WorkDate.ToDateTime(TimeOnly.MinValue);
        var end = shift.End ?? shift.WorkDate.AddDays(1).ToDateTime(TimeOnly.MinValue);
        return now < start ? ShiftPhase.Upcoming : now < end ? ShiftPhase.InProgress : ShiftPhase.Ended;
    }

    /// <summary>
    /// One guard's punches, in time order, matched to shifts: a punch with no session open starts one at the shift whose start is nearest
    /// (within <see cref="MaxDrift"/>); later punches up to the shift's end plus <see cref="OutWindow"/> are its time-out (the last one wins;
    /// one within <see cref="MinOnDuty"/> of the time-in is a duplicate). So a day-shift guard's 6 PM time-out closes the day shift instead of
    /// counting them in for the night shift that starts then.
    /// </summary>
    private static List<(ShiftInput Shift, GuardSession Session)> Match(
        IReadOnlyList<PunchInput> punches, IReadOnlyList<ShiftInput> shifts, Dictionary<Guid, List<GuardSession>> claimed)
    {
        var matched = new List<(ShiftInput, GuardSession)>();
        ShiftInput? openShift = null;
        GuardSession? open = null;
        foreach (var punch in punches)
        {
            if (open is not null && openShift is not null && punch.At <= OpenUntil(openShift))
            {
                if (punch.At - open.In >= MinOnDuty)
                    open = open with { Out = punch.At };
                continue;
            }

            if (open is not null)
                matched.Add((openShift!, open));
            openShift = BestShift(punch, shifts, claimed);
            open = openShift is null ? null : new GuardSession(punch.GuardId, punch.SiteId, punch.PostId, punch.At, null);
        }
        if (open is not null)
            matched.Add((openShift!, open));
        return matched;
    }

    private static DateTime OpenUntil(ShiftInput shift) =>
        (shift.End ?? shift.WorkDate.AddDays(1).ToDateTime(TimeOnly.MinValue)) + OutWindow;

    /// <summary>The shift of the punch's post nearest its time; else, with the post unknown or unplanned, the site's shift that needs people most.</summary>
    private static ShiftInput? BestShift(PunchInput punch, IReadOnlyList<ShiftInput> shifts, Dictionary<Guid, List<GuardSession>> claimed)
    {
        bool Fits(ShiftInput s) =>
            s.Start is { } start ? (punch.At - start).Duration() <= MaxDrift
            : DateOnly.FromDateTime(punch.At) == s.WorkDate;

        double Distance(ShiftInput s) => s.Start is { } start ? (punch.At - start).Duration().TotalMinutes : double.MaxValue / 2;

        var atPost = punch.PostId is { } postId ? shifts.Where(s => s.PostId == postId && Fits(s)).ToList() : [];
        if (atPost.Count > 0)
            return atPost.OrderBy(Distance).First();

        return shifts.Where(s => s.SiteId == punch.SiteId && Fits(s))
            .OrderByDescending(s => s.Required - claimed[s.ShiftId].Select(x => x.GuardId).Distinct().Count() > 0)
            .ThenBy(Distance)
            .FirstOrDefault();
    }

    private static IReadOnlyList<MissingGuard> Missing(
        IReadOnlyList<ShiftInput> shifts, IReadOnlyList<AssignmentInput> assignments, Dictionary<Guid, List<GuardSession>> claimed, DateTime now, LiveRules settings)
    {
        var missing = new List<MissingGuard>();
        foreach (var day in shifts.GroupBy(s => (s.PostId, s.WorkDate)))
        {
            var seen = day.SelectMany(s => claimed[s.ShiftId]).Select(s => s.GuardId).ToHashSet();
            // Absent once the absent time of the post's last shift that day has passed (we can't tell which shift a guard was due on).
            var absentFrom = day.Max(s => s.Start?.AddMinutes(settings.AbsentAfterMinutes) ?? s.WorkDate.AddDays(1).ToDateTime(TimeOnly.MinValue));
            var dueFrom = day.Min(s => s.Start ?? s.WorkDate.ToDateTime(TimeOnly.MinValue));
            if (now < dueFrom)
                continue;
            foreach (var a in assignments.Where(a => a.PostId == day.Key.PostId && Active(a, day.Key.WorkDate) && !seen.Contains(a.GuardId)).DistinctBy(a => a.GuardId))
                missing.Add(new MissingGuard(a.PostId, day.Key.WorkDate, a.GuardId, a.Role, now >= absentFrom));
        }
        return missing;
    }

    private static bool Active(AssignmentInput a, DateOnly day) => a.From <= day && (a.To is null || a.To >= day);
}
