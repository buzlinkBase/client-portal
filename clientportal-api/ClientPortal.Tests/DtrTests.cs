using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Core.Services;
using ClientPortal.Core.Services.Dtr;
using ClientPortal.Domain.Entities;
using ClientPortal.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Tests;

/// <summary>A client with two sites, two posts, two guards and a client admin, plus the services needed to push and review time logs.</summary>
public class DtrFixture : Fixture
{
    public IngestionService Ingest { get; }
    public DtrQueryService Query { get; }
    public DtrPeriodService Periods { get; }
    public IntegrationSourceService Sources { get; }
    public IngestContext Ctx { get; }
    public Client Client { get; private set; } = null!;
    public Actor Admin { get; private set; } = null!;
    public static readonly DateOnly Day = new(2026, 10, 1);

    public DtrFixture()
    {
        var clock = TimeProvider.System;
        Ingest = new IngestionService(Db, clock);
        Query = new DtrQueryService(Db);
        Periods = new DtrPeriodService(Db, new ActivityRecorder(Db, clock), clock);
        Sources = new IntegrationSourceService(Db, clock);
        Ctx = new IngestContext(AgencyId, Guid.NewGuid(), "hris");
    }

    public async Task<DtrFixture> SeedAsync()
    {
        await Ingest.UpsertClientsAsync(Ctx, [new("c1", "LGU", "LGU Cordova")]);
        await Ingest.UpsertSitesAsync(Ctx, [new("s1", "c1", "HALL", "City Hall"), new("s2", "c1", "PIER", "Pier")]);
        await Ingest.UpsertPostsAsync(Ctx, [new("p1", "s1", "GATE", "Main gate"), new("p2", "s2", "DOCK", "Dock")]);
        await Ingest.UpsertGuardsAsync(Ctx, [new("g1", "c1", "G1", "Juan Dela Cruz"), new("g2", "c1", "G2", "Maria Santos")]);
        Client = await Db.Clients.FirstAsync();
        Client.IsActive = true;
        await Db.SaveChangesAsync();
        Admin = new Actor(AgencyId, Client.Id, Guid.NewGuid(), "Client Admin", false, true, Permissions.All.Select(p => p.Key).ToHashSet());
        return this;
    }

    public static DtrIngest Row(string id, string site = "s1", string post = "p1", string guard = "g1", DateOnly? day = null, bool timeOut = true, decimal ot = 0, bool otApproved = false) =>
        new(id, "c1", site, post, guard, day ?? Day, "Day", (day ?? Day).ToDateTime(new TimeOnly(6, 0)), timeOut ? (day ?? Day).ToDateTime(new TimeOnly(18, 0)) : null,
            60, 0, 0, 11, ot, 0, 0, otApproved, [new(Day.ToDateTime(new TimeOnly(6, 0)), "in")]);

    public Actor Reviewer(params string[] permissions) =>
        new(AgencyId, Client.Id, Guid.NewGuid(), "Reviewer", false, false, permissions.ToHashSet());

    public async Task<Guid> UserWithSitesAsync(params string[] siteExternalIds)
    {
        var user = new ClientUser { AgencyId = AgencyId, ClientId = Client.Id, Email = $"{Guid.NewGuid():N}@x.test", FullName = "Reviewer" };
        Db.Users.Add(user);
        foreach (var ext in siteExternalIds)
        {
            var site = await Db.Sites.FirstAsync(s => s.ExternalId == ext);
            Db.UserSites.Add(new UserSiteAssignment { AgencyId = AgencyId, UserId = user.Id, SiteId = site.Id });
        }
        await Db.SaveChangesAsync();
        return user.Id;
    }
}

public class IngestionTests
{
    [Fact]
    public async Task Pushing_the_same_batch_twice_changes_nothing()
    {
        var f = await new DtrFixture().SeedAsync();
        var batch = new[] { DtrFixture.Row("r1"), DtrFixture.Row("r2", guard: "g2") };
        (await f.Ingest.UpsertDtrAsync(f.Ctx, batch)).Accepted.Should().Be(2);
        (await f.Ingest.UpsertDtrAsync(f.Ctx, batch)).Accepted.Should().Be(2);
        (await f.Db.DtrRecords.CountAsync()).Should().Be(2);
        (await f.Db.DtrPunches.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task A_bad_row_is_reported_and_the_rest_are_saved()
    {
        var f = await new DtrFixture().SeedAsync();
        var result = await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("ok"), DtrFixture.Row("bad", guard: "nobody")]);
        result.Accepted.Should().Be(1);
        result.Errors.Should().ContainSingle(e => e.ExternalId == "bad" && e.Error.Contains("Unknown guard"));
        (await f.Db.DtrRecords.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task A_post_must_belong_to_the_stated_site()
    {
        var f = await new DtrFixture().SeedAsync();
        var result = await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("x", site: "s1", post: "p2")]);
        result.Rejected.Should().Be(1);
    }

    [Fact]
    public async Task Anomalies_are_detected_on_ingest()
    {
        var f = await new DtrFixture().SeedAsync();
        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a", timeOut: false, ot: 2)]);
        var types = (await f.Db.DtrAnomalies.ToListAsync()).Select(a => a.Type).ToList();
        types.Should().BeEquivalentTo([AnomalyType.MissingTimeOut, AnomalyType.UnapprovedOvertime]);
    }

    [Fact]
    public async Task Correcting_a_record_replaces_its_anomalies()
    {
        var f = await new DtrFixture().SeedAsync();
        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a", timeOut: false)]);
        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a", timeOut: true)]);
        (await f.Db.DtrAnomalies.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Same_external_id_from_another_source_is_a_different_record()
    {
        var f = await new DtrFixture().SeedAsync();
        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("r1")]);
        await f.Ingest.UpsertDtrAsync(f.Ctx with { SourceName = "other-system" }, [DtrFixture.Row("r1")]);
        (await f.Db.DtrRecords.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task New_clients_start_inactive_with_their_modules_switched_on()
    {
        var f = new DtrFixture();
        await f.Ingest.UpsertClientsAsync(f.Ctx, [new("c9", "NEW", "New Client")]);
        var client = await f.Db.Clients.SingleAsync();
        client.IsActive.Should().BeFalse();
        (await f.Db.ModuleSwitches.AnyAsync(m => m.ClientId == client.Id && m.Module == PortalModule.TimeLogs && m.Enabled)).Should().BeTrue();
        // A client's roles are Tenant Service's, not seeded here.
        (await f.Db.Roles.AnyAsync(r => r.ClientId == client.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task New_and_renamed_clients_are_introduced_to_tenant_service_and_an_outage_there_does_not_fail_the_batch()
    {
        var f = new DtrFixture();
        var tenant = new FakeTenant(new FakeIdentity());
        var ingest = new IngestionService(f.Db, TimeProvider.System, tenant);

        await ingest.UpsertClientsAsync(f.Ctx, [new("c9", "NEW", "New Client")]);
        tenant.UpsertCalls.Should().Be(1);

        await ingest.UpsertClientsAsync(f.Ctx, [new("c9", "NEW", "New Client")]);
        tenant.UpsertCalls.Should().Be(1, "nothing changed, so nothing is sent");

        await ingest.UpsertClientsAsync(f.Ctx, [new("c9", "NEW", "Renamed Client")]);
        tenant.UpsertCalls.Should().Be(2);

        tenant.Outage = true;
        var result = await ingest.UpsertClientsAsync(f.Ctx, [new("c10", "TWO", "Second Client")]);
        result.Rejected.Should().Be(0);
        (await f.Db.Clients.CountAsync()).Should().Be(2, "the client is saved here whatever Tenant Service does");
    }

    [Fact]
    public async Task Oversized_and_empty_batches_are_refused()
    {
        var f = await new DtrFixture().SeedAsync();
        await FluentActions.Awaiting(() => f.Ingest.UpsertDtrAsync(f.Ctx, [])).Should().ThrowAsync<PortalException>();
        var big = Enumerable.Range(0, IngestionService.MaxBatch + 1).Select(i => DtrFixture.Row($"r{i}")).ToList();
        (await FluentActions.Awaiting(() => f.Ingest.UpsertDtrAsync(f.Ctx, big)).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(413);
    }
}

public class VerificationTests
{
    private static VerifyPeriodRequest Range(DtrFixture f, Guid? site = null) => new(f.Client.Id, DtrFixture.Day, DtrFixture.Day, site);

    [Fact]
    public async Task Verify_is_blocked_by_missing_punches_until_the_source_fixes_them()
    {
        var f = await new DtrFixture().SeedAsync();
        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a", timeOut: false)]);
        (await f.Periods.PreviewAsync(f.AgencyActor, Range(f))).Should().ContainSingle(b => b.Type == AnomalyType.MissingTimeOut);
        (await FluentActions.Awaiting(() => f.Periods.VerifyAsync(f.AgencyActor, Range(f))).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(409);

        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a")]);
        var period = await f.Periods.VerifyAsync(f.AgencyActor, Range(f));
        period.Status.Should().Be(PeriodStatus.Verified);
    }

    [Fact]
    public async Task Verified_records_and_their_dates_are_locked_against_the_source()
    {
        var f = await new DtrFixture().SeedAsync();
        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a")]);
        await f.Periods.VerifyAsync(f.AgencyActor, Range(f));

        var edit = await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a", ot: 3)]);
        edit.Errors.Should().ContainSingle(e => e.Error.Contains("locked"));
        var late = await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("brand-new", guard: "g2")]);
        late.Errors.Should().ContainSingle(e => e.Error.Contains("locked"));
    }

    [Fact]
    public async Task Overlapping_verification_is_refused_and_reopen_unlocks()
    {
        var f = await new DtrFixture().SeedAsync();
        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a")]);
        var period = await f.Periods.VerifyAsync(f.AgencyActor, Range(f));
        await FluentActions.Awaiting(() => f.Periods.VerifyAsync(f.AgencyActor, Range(f))).Should().ThrowAsync<PortalException>();

        await f.Periods.ReopenAsync(f.AgencyActor, period.Id);
        (await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a", ot: 3)])).Accepted.Should().Be(1);
    }

    [Fact]
    public async Task Client_signs_off_and_then_the_period_cannot_be_reopened()
    {
        var f = await new DtrFixture().SeedAsync();
        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a")]);
        var period = await f.Periods.VerifyAsync(f.AgencyActor, Range(f));

        var signed = await f.Periods.SignOffAsync(f.Admin, period.Id);
        signed.Status.Should().Be(PeriodStatus.SignedOff);
        (await f.Db.DtrRecords.SingleAsync()).Status.Should().Be(DtrStatus.SignedOff);
        (await FluentActions.Awaiting(() => f.Periods.ReopenAsync(f.AgencyActor, period.Id)).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(409);
    }

    [Fact]
    public async Task Sign_off_needs_the_permission_and_the_sites_of_the_period()
    {
        var f = await new DtrFixture().SeedAsync();
        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a"), DtrFixture.Row("b", site: "s2", post: "p2", guard: "g2")]);
        var period = await f.Periods.VerifyAsync(f.AgencyActor, Range(f));

        var noPermission = f.Reviewer(Permissions.TimeLogsView);
        (await FluentActions.Awaiting(() => f.Periods.SignOffAsync(noPermission, period.Id)).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);

        var oneSite = new Actor(f.AgencyId, f.Client.Id, await f.UserWithSitesAsync("s1"), "Supervisor", false, false, new HashSet<string> { Permissions.TimeLogsSignoff });
        (await FluentActions.Awaiting(() => f.Periods.SignOffAsync(oneSite, period.Id)).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);

        var bothSites = new Actor(f.AgencyId, f.Client.Id, await f.UserWithSitesAsync("s1", "s2"), "Supervisor", false, false, new HashSet<string> { Permissions.TimeLogsSignoff });
        (await f.Periods.SignOffAsync(bothSites, period.Id)).Status.Should().Be(PeriodStatus.SignedOff);
    }

    [Fact]
    public async Task Agency_cannot_sign_off_on_the_clients_behalf()
    {
        var f = await new DtrFixture().SeedAsync();
        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a")]);
        var period = await f.Periods.VerifyAsync(f.AgencyActor, Range(f));
        await FluentActions.Awaiting(() => f.Periods.SignOffAsync(f.AgencyActor, period.Id)).Should().ThrowAsync<PortalException>();
    }

    [Fact]
    public async Task Reviewers_can_flag_lines_of_their_sites_only()
    {
        var f = await new DtrFixture().SeedAsync();
        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a"), DtrFixture.Row("b", site: "s2", post: "p2", guard: "g2")]);
        var a = await f.Db.DtrRecords.FirstAsync(r => r.ExternalId == "a");
        var b = await f.Db.DtrRecords.FirstAsync(r => r.ExternalId == "b");
        var reviewer = new Actor(f.AgencyId, f.Client.Id, await f.UserWithSitesAsync("s1"), "Reviewer", false, false, new HashSet<string> { Permissions.TimeLogsReview });

        (await f.Periods.AddFlagAsync(reviewer, a.Id, new FlagRequest("Guard was absent"))).Comment.Should().Be("Guard was absent");
        (await FluentActions.Awaiting(() => f.Periods.AddFlagAsync(reviewer, b.Id, new FlagRequest("x"))).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(404);
    }
}

public class FlagListTests
{
    [Fact]
    public async Task Agency_lists_open_flags_and_resolving_hides_them()
    {
        var f = await new DtrFixture().SeedAsync();
        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a")]);
        var record = await f.Db.DtrRecords.SingleAsync();
        var flag = await f.Periods.AddFlagAsync(f.Admin, record.Id, new FlagRequest("Guard was not there"));

        var open = await f.Periods.ListFlagsAsync(f.AgencyActor, f.Client.Id, false);
        open.Should().ContainSingle(x => x.Comment == "Guard was not there" && x.GuardName == "Juan Dela Cruz" && x.SiteName == "City Hall");

        await f.Periods.ResolveFlagAsync(f.AgencyActor, flag.Id);
        (await f.Periods.ListFlagsAsync(f.AgencyActor, f.Client.Id, false)).Should().BeEmpty();
        (await f.Periods.ListFlagsAsync(f.AgencyActor, f.Client.Id, true)).Should().HaveCount(1);
    }

    [Fact]
    public async Task Client_users_cannot_use_the_agency_flag_list()
    {
        var f = await new DtrFixture().SeedAsync();
        await FluentActions.Awaiting(() => f.Periods.ListFlagsAsync(f.Admin, null, false)).Should().ThrowAsync<PortalException>();
    }
}

public class TimeLogVisibilityTests
{
    private static DtrQuery Q(DtrFixture f) => new(f.Client.Id, DtrFixture.Day, DtrFixture.Day, null, null, null, null);

    [Fact]
    public async Task Non_admin_sees_only_assigned_sites_and_admin_sees_all()
    {
        var f = await new DtrFixture().SeedAsync();
        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a"), DtrFixture.Row("b", site: "s2", post: "p2", guard: "g2")]);
        var reviewer = new Actor(f.AgencyId, f.Client.Id, await f.UserWithSitesAsync("s1"), "R", false, false, new HashSet<string> { Permissions.TimeLogsView });

        (await f.Query.ListAsync(reviewer, Q(f))).Rows.Should().ContainSingle(r => r.SiteName == "City Hall");
        (await f.Query.ListAsync(f.Admin, Q(f))).Total.Should().Be(2);
    }

    [Fact]
    public async Task User_with_no_assigned_sites_sees_nothing()
    {
        var f = await new DtrFixture().SeedAsync();
        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a")]);
        var reviewer = new Actor(f.AgencyId, f.Client.Id, await f.UserWithSitesAsync(), "R", false, false, new HashSet<string> { Permissions.TimeLogsView });
        (await f.Query.ListAsync(reviewer, Q(f))).Total.Should().Be(0);
    }

    [Fact]
    public async Task Another_clients_logs_are_unreachable_and_the_module_switch_is_honoured()
    {
        var f = await new DtrFixture().SeedAsync();
        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a")]);

        var other = new Actor(f.AgencyId, Guid.NewGuid(), Guid.NewGuid(), "Other", false, true, new HashSet<string>());
        await FluentActions.Awaiting(() => f.Query.ListAsync(other, Q(f))).Should().ThrowAsync<PortalException>();

        var switchRow = await f.Db.ModuleSwitches.FirstAsync(m => m.ClientId == f.Client.Id && m.Module == PortalModule.TimeLogs);
        switchRow.Enabled = false;
        await f.Db.SaveChangesAsync();
        await FluentActions.Awaiting(() => f.Query.ListAsync(f.Admin, Q(f))).Should().ThrowAsync<PortalException>();
        (await f.Query.ListAsync(f.AgencyActor, Q(f))).Total.Should().Be(1);
    }

    [Fact]
    public async Task Totals_and_filters_work()
    {
        var f = await new DtrFixture().SeedAsync();
        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a", ot: 2, otApproved: true), DtrFixture.Row("b", guard: "g2")]);
        var all = await f.Query.ListAsync(f.Admin, Q(f));
        all.Totals.Regular.Should().Be(22);
        all.Totals.Overtime.Should().Be(2);

        (await f.Query.ListAsync(f.Admin, Q(f) with { Guard = "Maria" })).Rows.Should().ContainSingle(r => r.GuardName == "Maria Santos");
    }

    [Fact]
    public async Task Range_longer_than_the_limit_is_refused()
    {
        var f = await new DtrFixture().SeedAsync();
        var q = Q(f) with { To = DtrFixture.Day.AddDays(DtrQueryService.MaxRangeDays + 1) };
        await FluentActions.Awaiting(() => f.Query.ListAsync(f.Admin, q)).Should().ThrowAsync<PortalException>();
    }

    [Fact]
    public async Task Headcount_flags_short_and_over_staffed_posts()
    {
        var f = await new DtrFixture().SeedAsync();
        await f.Ingest.UpsertSchedulesAsync(f.Ctx, [new("p1", DtrFixture.Day, "Day", 2), new("p2", DtrFixture.Day, "Day", 1)]);
        // Gate: 1 of 2 guards showed up. Dock: 2 showed up for 1 required.
        await f.Ingest.UpsertDtrAsync(f.Ctx,
        [
            DtrFixture.Row("a"),
            DtrFixture.Row("b", site: "s2", post: "p2"),
            DtrFixture.Row("c", site: "s2", post: "p2", guard: "g2"),
        ]);

        var rows = await f.Query.HeadcountAsync(f.Admin, Q(f));
        rows.Single(r => r.PostName == "Main gate").Status.Should().Be(StaffingStatus.Short);
        rows.Single(r => r.PostName == "Dock").Status.Should().Be(StaffingStatus.Over);
        rows.Single(r => r.PostName == "Main gate").Actual.Should().Be(1);
    }

    [Fact]
    public async Task Csv_export_needs_export_permission_and_neutralises_formulas()
    {
        var f = await new DtrFixture().SeedAsync();
        var guard = await f.Db.Guards.FirstAsync(g => g.ExternalId == "g1");
        guard.FullName = "=HYPERLINK(\"http://evil\")";
        await f.Db.SaveChangesAsync();
        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a")]);

        var viewOnly = f.Reviewer(Permissions.TimeLogsView);
        (await FluentActions.Awaiting(() => f.Query.ExportCsvAsync(viewOnly, Q(f))).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);

        var csv = await f.Query.ExportCsvAsync(f.Admin, Q(f));
        csv.Should().Contain("'=HYPERLINK").And.NotContain(",=HYPERLINK");
        csv.Should().Contain("in 2026-10-01 06:00:00");
    }
}

public class IntegrationKeyTests
{
    [Fact]
    public async Task Key_authenticates_until_rotated_or_disabled_and_is_not_stored_in_clear()
    {
        var f = new DtrFixture();
        var created = await f.Sources.CreateAsync(f.AgencyActor, new CreateSourceRequest("Legacy payroll"));
        (await f.Db.IntegrationSources.SingleAsync()).KeyHash.Should().NotContain(created.ApiKey.Split('.')[1]);

        var ctx = await f.Sources.AuthenticateAsync(created.ApiKey);
        ctx.Should().NotBeNull();
        ctx!.AgencyId.Should().Be(f.AgencyId);
        ctx.SourceName.Should().Be("Legacy payroll");

        (await f.Sources.AuthenticateAsync(created.ApiKey + "0")).Should().BeNull();
        (await f.Sources.AuthenticateAsync("garbage")).Should().BeNull();
        (await f.Sources.AuthenticateAsync(null)).Should().BeNull();

        var rotated = await f.Sources.RotateAsync(f.AgencyActor, created.Source.Id);
        (await f.Sources.AuthenticateAsync(created.ApiKey)).Should().BeNull();
        (await f.Sources.AuthenticateAsync(rotated.ApiKey)).Should().NotBeNull();

        await f.Sources.SetActiveAsync(f.AgencyActor, created.Source.Id, false);
        (await f.Sources.AuthenticateAsync(rotated.ApiKey)).Should().BeNull();
    }

    [Fact]
    public async Task Only_agency_can_manage_keys()
    {
        var f = await new DtrFixture().SeedAsync();
        await FluentActions.Awaiting(() => f.Sources.CreateAsync(f.Admin, new CreateSourceRequest("x1"))).Should().ThrowAsync<PortalException>();
    }
}
