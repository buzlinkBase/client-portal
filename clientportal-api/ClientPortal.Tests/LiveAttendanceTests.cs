using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Core.Services;
using ClientPortal.Core.Services.Live;
using ClientPortal.Domain.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClientPortal.Tests;

/// <summary>A clock stopped at a moment; set <see cref="Utc"/> to move it.</summary>
public sealed class FixedClock(DateTime utc) : TimeProvider
{
    public DateTime Utc { get; set; } = utc;

    /// <summary>A clock at a Philippine local time.</summary>
    public static FixedClock AtLocal(DateTime local) => new(DateTime.SpecifyKind(local.AddHours(-8), DateTimeKind.Utc));

    public void SetLocal(DateTime local) => Utc = DateTime.SpecifyKind(local.AddHours(-8), DateTimeKind.Utc);

    public override DateTimeOffset GetUtcNow() => new(Utc, TimeSpan.Zero);
}

/// <summary>The live status rules: who is in, late, out early, not yet in or absent, and where a punch belongs.</summary>
public class LiveStatusEngineTests
{
    private static readonly DateOnly Day = new(2026, 10, 1);
    private static readonly Guid Client = Guid.NewGuid();
    private static readonly Guid Site = Guid.NewGuid();
    private static readonly Guid Gate = Guid.NewGuid();
    private static readonly Guid Dock = Guid.NewGuid();

    private static DateTime At(int hour, int minute = 0, int addDays = 0) => Day.AddDays(addDays).ToDateTime(new TimeOnly(hour, minute));

    private static ShiftInput DayShift(Guid? post = null, int required = 2) => new(Guid.NewGuid(), Client, Site, post ?? Gate, "DS", Day, At(6), At(18), required);

    private static ShiftInput NightShift(Guid? post = null, int required = 1) => new(Guid.NewGuid(), Client, Site, post ?? Gate, "NS", Day, At(18), At(6, addDays: 1), required);

    private static PunchInput Punch(Guid guard, DateTime at, Guid? post = null) => new(Site, post ?? Gate, guard, at);

    private static LiveSnapshot Evaluate(DateTime now, IReadOnlyList<ShiftInput> shifts, IReadOnlyList<PunchInput> punches, IReadOnlyList<AssignmentInput>? assignments = null) =>
        LiveStatusEngine.Default.Evaluate(shifts, assignments ?? [], punches, now, new LiveRules(15, 120));

    [Fact]
    public void On_time_late_early_out_and_completed_guards_get_their_status()
    {
        var onTime = Guid.NewGuid();
        var late = Guid.NewGuid();
        var early = Guid.NewGuid();
        var done = Guid.NewGuid();
        var shift = DayShift(required: 4);
        var punches = new[]
        {
            Punch(onTime, At(5, 50)),
            Punch(late, At(6, 40)),
            Punch(early, At(6)), Punch(early, At(15)),
            Punch(done, At(6)), Punch(done, At(18, 2)),
        };

        var live = Evaluate(At(19), [shift], punches).Shifts.Single();
        var byGuard = live.Guards.ToDictionary(g => g.GuardId);

        byGuard[onTime].Status.Should().Be(GuardLiveStatus.OnDuty);
        byGuard[late].Should().Match<GuardLive>(g => g.Status == GuardLiveStatus.Late && g.LateMinutes == 40);
        var outAt = At(15);
        byGuard[early].Should().Match<GuardLive>(g => g.Status == GuardLiveStatus.Undertime && g.UndertimeMinutes == 180 && g.Out == outAt);
        byGuard[done].Status.Should().Be(GuardLiveStatus.OffDuty);
        live.Should().Match<ShiftLive>(s => s.Present == 4 && s.Late == 1 && s.Undertime == 1 && s.Phase == ShiftPhase.Ended && s.OnDuty == 0);
    }

    [Fact]
    public void A_day_shift_guard_clocking_out_at_the_night_shift_s_start_is_not_counted_on_the_night_shift()
    {
        var dayGuard = Guid.NewGuid();
        var nightGuard = Guid.NewGuid();
        var ds = DayShift(required: 1);
        var ns = NightShift(required: 1);

        var live = Evaluate(At(19), [ds, ns], [Punch(dayGuard, At(6)), Punch(dayGuard, At(18)), Punch(nightGuard, At(17, 55))]);

        live.Shifts.Single(s => s.Shift.ShiftName == "DS").Guards.Select(g => g.GuardId).Should().Equal(dayGuard);
        live.Shifts.Single(s => s.Shift.ShiftName == "NS").Guards.Select(g => g.GuardId).Should().Equal(nightGuard);
        live.Shifts.Single(s => s.Shift.ShiftName == "NS").Should().Match<ShiftLive>(s => s.OnDuty == 1 && s.Short == 0 && s.Phase == ShiftPhase.InProgress);
    }

    [Fact]
    public void A_punch_that_only_names_the_site_fills_the_site_s_shift_that_needs_people()
    {
        var reliever = Guid.NewGuid();
        var gate = DayShift(Gate, required: 1);
        var dock = DayShift(Dock, required: 1);
        var regular = Guid.NewGuid();

        var live = Evaluate(At(8), [gate, dock], [Punch(regular, At(6), Gate), new PunchInput(Site, null, reliever, At(6, 5))]);

        live.Shifts.Single(s => s.Shift.PostId == Dock).Guards.Should().ContainSingle(g => g.GuardId == reliever && !g.Assigned);
        live.Shifts.Should().OnlyContain(s => s.Short == 0);
    }

    [Fact]
    public void Missing_people_are_not_yet_in_during_the_grace_then_short_then_absent()
    {
        var shift = DayShift(required: 2);
        var one = Guid.NewGuid();

        Evaluate(At(6, 10), [shift], [Punch(one, At(6))]).Shifts.Single()
            .Should().Match<ShiftLive>(s => s.Present == 1 && s.NotYetIn == 1 && s.Short == 0 && !s.Uncovered);
        Evaluate(At(7), [shift], [Punch(one, At(6))]).Shifts.Single()
            .Should().Match<ShiftLive>(s => s.NotYetIn == 1 && s.Short == 1 && s.Uncovered);
        Evaluate(At(8, 30), [shift], [Punch(one, At(6))]).Shifts.Single()
            .Should().Match<ShiftLive>(s => s.NotYetIn == 0 && s.Absent == 1 && s.Short == 1);
    }

    [Fact]
    public void Deployed_guards_with_no_punch_are_listed_as_missing_and_absent_after_the_absent_time()
    {
        var regular = Guid.NewGuid();
        var assignments = new[] { new AssignmentInput(Gate, regular, "Regular", Day.AddDays(-10), null) };

        Evaluate(At(5), [DayShift()], [], assignments).Missing.Should().BeEmpty("nobody is due before the first shift starts");
        Evaluate(At(7), [DayShift()], [], assignments).Missing.Should().ContainSingle(m => m.GuardId == regular && !m.Absent);
        Evaluate(At(9), [DayShift()], [], assignments).Missing.Should().ContainSingle(m => m.GuardId == regular && m.Absent);
        Evaluate(At(9), [DayShift()], [Punch(regular, At(6))], assignments).Missing.Should().BeEmpty();
    }

    [Fact]
    public void The_fill_rate_counts_started_shifts_and_nobody_beyond_a_shift_s_requirement()
    {
        var gate = DayShift(Gate, required: 2);
        var dock = DayShift(Dock, required: 2);
        var later = NightShift(Gate, required: 5);
        var punches = new[]
        {
            Punch(Guid.NewGuid(), At(6), Gate), Punch(Guid.NewGuid(), At(6), Gate), Punch(Guid.NewGuid(), At(6), Gate),
        };

        var tiles = LiveDashboardService.Tiles(Evaluate(At(8), [gate, dock, later], punches));

        tiles.FillRate.Should().Be(0.5m, "2 of the 4 needed on the started shifts; the third guard at the gate doesn't cover the dock");
        tiles.Required.Should().Be(9);
        tiles.Short.Should().Be(2);
    }
}

/// <summary>HRIS's live feed stored in the portal, the dashboards built on it, and the "post not covered" alerts.</summary>
public class LiveDashboardTests
{
    private static readonly DateOnly Day = DtrFixture.Day;

    private sealed class LiveFixture
    {
        public DtrFixture F { get; private set; } = null!;
        public FixedClock Clock { get; } = FixedClock.AtLocal(Day.ToDateTime(new TimeOnly(7, 30)));
        public RecordingLive Live { get; } = new();
        public HrisLiveService Feed { get; private set; } = null!;
        public LiveDashboardService Dashboard { get; private set; } = null!;

        public async Task<LiveFixture> SeedAsync()
        {
            F = await new DtrFixture().SeedAsync();
            Feed = new HrisLiveService(F.Db, F.Ingest, Live, Clock);
            Dashboard = new LiveDashboardService(F.Db, new NotificationService(F.Db, Live, Clock), F.Email, Options.Create(new PortalSettings()), Clock);
            return this;
        }

        /// <summary>Agency operations staff (see and manage live monitoring).</summary>
        public Actor Ops => new(F.AgencyId, null, Guid.NewGuid(), "Ops", true, false, new HashSet<string>(),
            new HashSet<string> { AgencyPermissions.OperationsView, AgencyPermissions.OperationsManage });

        public Task<IngestResult> PlanAsync(params ShiftPlanIngest[] shifts) =>
            Feed.ApplyManningAsync(new HrisManning(F.AgencyId, Day, Day.AddDays(6), [], [], [], [], shifts,
                [new AssignmentIngest("p1", "g1", "Regular", Day.AddDays(-30), null, null), new AssignmentIngest("p1", "g2", "Regular", Day.AddDays(-30), null, null)]));

        public Task<IngestResult> PunchAsync(params LivePunchIngest[] punches) => Feed.RecordPunchesAsync(new HrisPunchBatch(F.AgencyId, [], [], [], [], punches));
    }

    private static DateTime At(int hour, int minute = 0) => Day.ToDateTime(new TimeOnly(hour, minute));

    private static ShiftPlanIngest Ds(string post = "p1", int required = 2) => new(post, Day, "DS", At(6), At(18), required);

    private static LivePunchIngest Punch(string id, string guard, DateTime at, string site = "s1", string? post = "p1") =>
        new(id, "c1", site, post, guard, at, "Device", "Gate reader");

    [Fact]
    public async Task Punches_are_stored_once_and_tell_the_client_s_open_dashboards()
    {
        var x = await new LiveFixture().SeedAsync();

        var first = await x.PunchAsync(Punch("a1", "g1", At(6)), Punch("a2", "nobody", At(6)));
        var again = await x.PunchAsync(Punch("a1", "g1", At(6)));

        first.Should().Match<IngestResult>(r => r.Accepted == 1 && r.Rejected == 1);
        first.Errors.Should().ContainSingle(e => e.ExternalId == "a2");
        again.Accepted.Should().Be(1);
        (await x.F.Db.LivePunches.CountAsync()).Should().Be(1);
        x.Live.AttendanceUpdates.Should().Equal(x.F.Client.Id);
    }

    [Fact]
    public async Task A_newer_plan_replaces_the_planned_shifts_of_its_days_but_keeps_schedules_from_time_logs()
    {
        var x = await new LiveFixture().SeedAsync();
        await x.F.Ingest.UpsertSchedulesAsync(x.F.Ctx, [new ScheduleIngest("p2", Day, "Day", 3)]);
        await x.PlanAsync(Ds(), new ShiftPlanIngest("p1", Day, "NS", At(18), At(6), 1));

        await x.PlanAsync(Ds(required: 3));

        var shifts = await x.F.Db.ScheduledShifts.ToListAsync();
        shifts.Should().HaveCount(2);
        var (start, end) = (At(6), At(18));
        shifts.Single(s => s.Planned).Should().Match<ScheduledShift>(s => s.ShiftName == "DS" && s.RequiredHeadcount == 3 && s.StartAt == start && s.EndAt == end);
        shifts.Single(s => !s.Planned).RequiredHeadcount.Should().Be(3);
        (await x.F.Db.PostAssignments.CountAsync()).Should().Be(2, "the deployments were replaced, not added again");
    }

    [Fact]
    public async Task Today_shows_who_is_on_duty_who_is_missing_and_the_latest_punches()
    {
        var x = await new LiveFixture().SeedAsync();
        await x.PlanAsync(Ds());
        await x.PunchAsync(Punch("a1", "g1", At(6, 40)));
        x.Clock.SetLocal(At(9));

        var today = await x.Dashboard.TodayAsync(x.F.Admin, new LiveQuery(null, null, null));

        today.Should().Match<LiveTodayDto>(t => t.HasPlan && t.Date == Day && t.Tiles.Required == 2 && t.Tiles.OnDuty == 1 && t.Tiles.Late == 1 && t.Tiles.Short == 1);
        today.Shifts.Single().Guards.Single().Should().Match<LiveGuardDto>(g => g.GuardName == "Juan Dela Cruz" && g.Status == GuardLiveStatus.Late && g.Role == "Regular");
        today.Missing.Should().ContainSingle(m => m.GuardName == "Maria Santos" && m.Absent);
        today.Log.Should().ContainSingle(p => p.GuardName == "Juan Dela Cruz" && p.SiteName == "City Hall" && p.PostName == "Main gate");
        today.BySiteShift.Should().ContainSingle(r => r.SiteName == "City Hall" && r.ShiftName == "DS" && r.Required == 2 && r.Present == 1);
    }

    [Fact]
    public async Task A_client_user_sees_only_their_sites_on_the_dashboard()
    {
        var x = await new LiveFixture().SeedAsync();
        await x.PlanAsync(Ds("p1"), Ds("p2"));
        var userId = await x.F.UserWithSitesAsync("s2");
        var viewer = new Actor(x.F.AgencyId, x.F.Client.Id, userId, "Reviewer", false, false, new HashSet<string> { Permissions.TimeLogsView });

        var today = await x.Dashboard.TodayAsync(viewer, new LiveQuery(null, null, null));

        today.Shifts.Should().ContainSingle().Which.SiteName.Should().Be("Pier");
        await FluentActions.Awaiting(() => x.Dashboard.TodayAsync(x.F.Reviewer(), new LiveQuery(null, null, null))).Should().ThrowAsync<PortalException>();
    }

    [Fact]
    public async Task Trends_use_time_logs_where_there_are_any_and_live_punches_elsewhere()
    {
        var x = await new LiveFixture().SeedAsync();
        await x.F.Ingest.UpsertDtrAsync(x.F.Ctx, [DtrFixture.Row("r1", day: Day.AddDays(-1)), DtrFixture.Row("r2", guard: "g2", day: Day.AddDays(-1))]);
        await x.F.Ingest.UpsertSchedulesAsync(x.F.Ctx, [new ScheduleIngest("p1", Day.AddDays(-1), "Day", 4)]);
        await x.PlanAsync(Ds());
        await x.PunchAsync(Punch("a1", "g1", At(6)));

        var trends = await x.Dashboard.TrendsAsync(x.F.Admin, new LiveQuery(null, null, null), 7);

        trends.Points.Should().HaveCount(7);
        trends.Points.Single(p => p.Date == Day.AddDays(-1)).Should().Match<TrendPointDto>(p => p.FromTimeLogs && p.Required == 4 && p.Present == 2 && p.AttendanceRate == 0.5m);
        trends.Points.Single(p => p.Date == Day).Should().Match<TrendPointDto>(p => !p.FromTimeLogs && p.Present == 1 && p.Required == 2);
        await FluentActions.Awaiting(() => x.Dashboard.TrendsAsync(x.F.Admin, new LiveQuery(null, null, null), 14)).Should().ThrowAsync<PortalException>();
    }

    [Fact]
    public async Task A_shift_still_short_after_the_alert_time_is_alerted_once_to_the_client_and_the_agency()
    {
        var x = await new LiveFixture().SeedAsync();
        await x.Dashboard.SaveAlertSettingsAsync(x.Ops, new CoverageAlertSettingsDto("ops@agency.test"));
        await x.PlanAsync(Ds(), Ds("p2", required: 1));
        // The gate is fully manned; nobody came to the dock.
        await x.PunchAsync(Punch("a1", "g1", At(6)), Punch("a2", "g2", At(6)));

        x.Clock.SetLocal(At(6, 20));
        (await x.Dashboard.RunCoverageAlertsAsync()).Should().Be(0, "too early to call");

        x.Clock.SetLocal(At(6, 45));
        var alerted = await x.Dashboard.RunCoverageAlertsAsync();
        var again = await x.Dashboard.RunCoverageAlertsAsync();

        alerted.Should().Be(1);
        again.Should().Be(0);
        (await x.F.Db.Notifications.SingleAsync()).Title.Should().Be("Dock (DS) is short 1 of 1");
        x.F.Email.Sent.Should().ContainSingle(m => m.To == "ops@agency.test" && m.Body.Contains("Dock") && m.Body.Contains("0 of 1"));
    }

    [Fact]
    public async Task The_agency_sees_every_client_and_the_posts_not_covered_now()
    {
        var x = await new LiveFixture().SeedAsync();
        await x.PlanAsync(Ds());
        await x.PunchAsync(Punch("a1", "g1", At(6)));
        x.Clock.SetLocal(At(9));

        var agency = await x.Dashboard.AgencyAsync(x.Ops);

        agency.Clients.Should().ContainSingle(c => c.ClientName == "LGU Cordova" && c.Uncovered == 1);
        agency.Uncovered.Should().ContainSingle(u => u.PostName == "Main gate" && u.Short == 1 && u.Present == 1);
        await FluentActions.Awaiting(() => x.Dashboard.AgencyAsync(x.F.Admin)).Should().ThrowAsync<PortalException>();
    }
}
