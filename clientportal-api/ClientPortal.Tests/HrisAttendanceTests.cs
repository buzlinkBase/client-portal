using ClientPortal.Core.Models;
using ClientPortal.Core.Services.Dtr;
using ClientPortal.Domain.Entities;
using ClientPortal.Infrastructure;
using FluentAssertions;
using MassTransit;
using MassTransit.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Onepunch.Common.Lib.DTO;

namespace ClientPortal.Tests;

/// <summary>Attendance HRIS sends over the message bus: rows it adds or replaces, rows it removes, and the answer it gets back.</summary>
public class HrisAttendanceTests
{
    // ---- removing rows -------------------------------------------------------------------------------------------

    [Fact]
    public async Task Removing_drops_pending_rows_with_their_punches_anomalies_and_flags()
    {
        var f = await new DtrFixture().SeedAsync();
        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a", timeOut: false), DtrFixture.Row("b", guard: "g2")]);
        var a = await f.Db.DtrRecords.SingleAsync(r => r.ExternalId == "a");
        f.Db.DtrFlags.Add(new DtrFlag { AgencyId = f.AgencyId, DtrRecordId = a.Id, ClientId = f.Client.Id, UserName = "x", Comment = "not on duty", At = DateTime.UtcNow });
        await f.Db.SaveChangesAsync();

        var result = await f.Ingest.RemoveDtrAsync(f.Ctx, ["a"]);

        result.Accepted.Should().Be(1);
        (await f.Db.DtrRecords.Select(r => r.ExternalId).ToListAsync()).Should().Equal("b");
        (await f.Db.DtrPunches.CountAsync(p => p.DtrRecordId == a.Id)).Should().Be(0);
        (await f.Db.DtrAnomalies.CountAsync(x => x.DtrRecordId == a.Id)).Should().Be(0);
        (await f.Db.DtrFlags.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Removing_a_row_the_portal_never_had_or_already_removed_changes_nothing()
    {
        var f = await new DtrFixture().SeedAsync();
        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a")]);

        (await f.Ingest.RemoveDtrAsync(f.Ctx, ["a", "never-sent"])).Should().Match<IngestResult>(r => r.Accepted == 2 && r.Rejected == 0);
        (await f.Ingest.RemoveDtrAsync(f.Ctx, ["a"])).Accepted.Should().Be(1);
        (await f.Db.DtrRecords.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Verified_rows_and_rows_in_a_locked_period_are_refused_and_kept()
    {
        var f = await new DtrFixture().SeedAsync();
        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("verified"), DtrFixture.Row("in-period", site: "s2", post: "p2", guard: "g2")]);
        var site2 = await f.Db.Sites.SingleAsync(s => s.ExternalId == "s2");
        // One row verified on its own; the other only covered by a locked period for its site.
        (await f.Db.DtrRecords.SingleAsync(r => r.ExternalId == "verified")).Status = DtrStatus.Verified;
        f.Db.DtrPeriods.Add(new DtrPeriod { AgencyId = f.AgencyId, ClientId = f.Client.Id, SiteId = site2.Id, From = DtrFixture.Day, To = DtrFixture.Day, Status = PeriodStatus.Verified, VerifiedBy = "agency" });
        await f.Db.SaveChangesAsync();

        var result = await f.Ingest.RemoveDtrAsync(f.Ctx, ["verified", "in-period"]);

        result.Rejected.Should().Be(2);
        result.Errors.Should().Contain(e => e.ExternalId == "verified" && e.Error.Contains("verified and locked"));
        result.Errors.Should().Contain(e => e.ExternalId == "in-period" && e.Error.Contains("period that was already verified"));
        (await f.Db.DtrRecords.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task Removing_only_touches_the_senders_own_rows()
    {
        var f = await new DtrFixture().SeedAsync();
        await f.Ingest.UpsertDtrAsync(f.Ctx with { SourceName = "other-system" }, [DtrFixture.Row("r1")]);

        await f.Ingest.RemoveDtrAsync(f.Ctx, ["r1"]);

        (await f.Db.DtrRecords.CountAsync()).Should().Be(1);
    }

    // ---- HRIS as a source ----------------------------------------------------------------------------------------

    private static HrisAttendanceUpsert Upsert(DtrFixture f, params DtrIngest[] records) => new(
        f.AgencyId,
        [new ClientIngest("c1", "LGU", "LGU Cordova")],
        [new SiteIngest("s1", "c1", "HALL", "City Hall")],
        [new PostIngest("p1", "s1", "GATE", "Main gate")],
        [new GuardIngest("g1", "c1", "G1", "Juan Dela Cruz")],
        [],
        records);

    [Fact]
    public async Task HRIS_rows_are_written_under_a_keyless_HRIS_source_parents_first()
    {
        var f = new DtrFixture();
        var service = new HrisAttendanceService(f.Db, f.Ingest, TimeProvider.System);

        var result = await service.UpsertAsync(Upsert(f, DtrFixture.Row("r1")));
        await service.UpsertAsync(Upsert(f, DtrFixture.Row("r1")));

        result.Should().Match<IngestResult>(r => r.Accepted == 1 && r.Rejected == 0);
        (await f.Db.DtrRecords.SingleAsync()).Source.Should().Be("HRIS");
        var source = await f.Db.IntegrationSources.SingleAsync();
        source.Should().Match<IntegrationSource>(s => s.Name == "HRIS" && !s.IsActive && s.KeyHash == "" && s.AgencyId == f.AgencyId);
        (await f.Db.Sites.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task HRIS_removals_use_the_same_source()
    {
        var f = new DtrFixture();
        var service = new HrisAttendanceService(f.Db, f.Ingest, TimeProvider.System);
        await service.UpsertAsync(Upsert(f, DtrFixture.Row("r1"), DtrFixture.Row("r2", day: DtrFixture.Day.AddDays(1))));

        var removed = await service.RemoveAsync(f.AgencyId, ["r1"]);

        removed.Accepted.Should().Be(1);
        (await f.Db.DtrRecords.Select(r => r.ExternalId).ToListAsync()).Should().Equal("r2");
    }

    [Fact]
    public async Task A_part_with_no_records_still_saves_its_parents()
    {
        var f = new DtrFixture();
        var service = new HrisAttendanceService(f.Db, f.Ingest, TimeProvider.System);

        var result = await service.UpsertAsync(Upsert(f));

        result.Accepted.Should().Be(0);
        (await f.Db.Guards.CountAsync()).Should().Be(1);
    }

    // ---- the consumer --------------------------------------------------------------------------------------------

    private static ServiceProvider Provider(IHrisAttendanceService service)
    {
        var services = new ServiceCollection();
        services.AddSingleton(service);
        services.AddSingleton(TimeProvider.System);
        services.AddMassTransitTestHarness(x => x.AddConsumer<HrisAttendanceConsumer, HrisAttendanceConsumerDefinition>());
        return services.BuildServiceProvider(true);
    }

    [Fact]
    public async Task Each_message_is_answered_with_the_result_and_the_company_header_HRIS_needs()
    {
        var tenant = Guid.NewGuid();
        var service = new Mock<IHrisAttendanceService>();
        service.Setup(s => s.RemoveAsync(tenant, It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IngestResult(1, 1, [new IngestRowError("r2", "This record is verified and locked; it can no longer be changed.")]));
        await using var provider = Provider(service.Object);
        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();

        await harness.Bus.Publish(new ClientPortalAttendanceRemoved { TenantId = tenant, BatchCode = "DTR-1", Reason = "Unposted", Part = 2, Parts = 3, RecordExternalIds = ["r1", "r2"] });

        (await harness.Published.Any<ClientPortalAttendanceResult>()).Should().BeTrue();
        var answer = harness.Published.Select<ClientPortalAttendanceResult>().Single().Context;
        answer.Message.Should().Match<ClientPortalAttendanceResult>(m =>
            m.TenantId == tenant && m.BatchCode == "DTR-1" && m.Operation == "Remove" && m.Part == 2 && m.Parts == 3 && m.Records == 2 && m.Accepted == 1 && m.Rejected == 1);
        answer.Message.Errors.Should().ContainSingle(e => e.ExternalId == "r2");
        answer.Headers.Get<string>("X-Tenant-ID").Should().Be(tenant.ToString());
    }

    [Fact]
    public async Task An_upsert_is_mapped_row_for_row_into_the_ingest_models()
    {
        var tenant = Guid.NewGuid();
        HrisAttendanceUpsert? seen = null;
        var service = new Mock<IHrisAttendanceService>();
        service.Setup(s => s.UpsertAsync(It.IsAny<HrisAttendanceUpsert>(), It.IsAny<CancellationToken>()))
            .Callback<HrisAttendanceUpsert, CancellationToken>((u, _) => seen = u)
            .ReturnsAsync(new IngestResult(1, 0, []));
        await using var provider = Provider(service.Object);
        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        var at = new DateTime(2026, 10, 1, 6, 0, 0);

        await harness.Bus.Publish(new ClientPortalAttendanceUpserted
        {
            TenantId = tenant, BatchCode = "DTR-1", Reason = "Approved",
            Clients = [new("c1", "LGU", "LGU")], Sites = [new("s1", "c1", "HALL", "Hall")], Posts = [new("p1", "s1", "MAIN", "Hall")],
            Guards = [new("g1", "c1", "G1", "Juan")], Schedules = [new("p1", DtrFixture.Day, "Day", 2)],
            Records = [new("r1", "c1", "s1", "p1", "g1", DtrFixture.Day, "Day", at, at.AddHours(12), 60, 5, 0, 11, 1, 0, 0, true, [new(at, "punch")])],
        });

        (await harness.Published.Any<ClientPortalAttendanceResult>(x => x.Context.Message.Operation == "Upsert")).Should().BeTrue();
        seen.Should().NotBeNull();
        seen!.AgencyId.Should().Be(tenant);
        seen.Schedules.Should().ContainSingle(s => s.RequiredHeadcount == 2);
        var row = seen.Records.Single();
        (row.ExternalId, row.LateMinutes, row.OvertimeHours, row.OvertimeApproved).Should().Be(("r1", 5, 1m, true));
        row.Punches.Should().ContainSingle(p => p.Kind == "punch" && p.At == at);
    }

    [Fact]
    public async Task Day_types_absences_leave_and_deployment_are_carried_from_the_message_to_the_stored_log()
    {
        var f = new DtrFixture();
        var service = new HrisAttendanceService(f.Db, f.Ingest, TimeProvider.System);
        var harnessService = new Mock<IHrisAttendanceService>();
        HrisAttendanceUpsert? seen = null;
        harnessService.Setup(s => s.UpsertAsync(It.IsAny<HrisAttendanceUpsert>(), It.IsAny<CancellationToken>()))
            .Callback<HrisAttendanceUpsert, CancellationToken>((u, _) => seen = u)
            .ReturnsAsync(new IngestResult(2, 0, []));
        await using var provider = Provider(harnessService.Object);
        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        var at = new DateTime(2026, 10, 1, 18, 0, 0);

        await harness.Bus.Publish(new ClientPortalAttendanceUpserted
        {
            TenantId = f.AgencyId, BatchCode = "DTR-2", Reason = "Approved",
            Clients = [new("c1", "LGU", "LGU Cordova")], Sites = [new("s1", "c1", "HALL", "City Hall")],
            Posts = [new("p1", "s1", "GATE", "Main gate", "Lady guard")], Guards = [new("g1", "c1", "G1", "Juan Dela Cruz")],
            Records =
            [
                new("worked", "c1", "s1", "p1", "g1", DtrFixture.Day, "NS", at, at.AddHours(12), 60, 0, 0, 0, 4, 8, 7.9833m, true, [],
                    DayType: "Legal", LegalHolidayHours: 7.9833m, HolidayOvertimeHours: 4, ScheduledStart: at, ScheduledEnd: at.AddHours(12),
                    ShiftKind: "Night", DeploymentRole: "Augmentation", EventTag: "CWE 2026"),
                new("absent", "c1", "s1", "p1", "g1", DtrFixture.Day.AddDays(1), "NS", null, null, 0, 0, 0, 0, 0, 0, 0, true, [], Absent: true),
            ],
        });
        (await harness.Published.Any<ClientPortalAttendanceResult>(x => x.Context.Message.BatchCode == "DTR-2")).Should().BeTrue();

        await service.UpsertAsync(seen!);

        (await f.Db.Posts.SingleAsync()).Position.Should().Be("Lady guard");
        var worked = await f.Db.DtrRecords.SingleAsync(r => r.ExternalId == "worked");
        worked.Should().Match<DtrRecord>(r => r.DayType == "Legal" && r.LegalHolidayHours == 7.9833m && r.HolidayOvertimeHours == 4 && r.ShiftKind == "Night"
            && r.DeploymentRole == "Augmentation" && r.EventTag == "CWE 2026" && r.ScheduledStart == at);
        var absent = await f.Db.DtrRecords.Include(r => r.Anomalies).SingleAsync(r => r.ExternalId == "absent");
        absent.Should().Match<DtrRecord>(r => r.Absent && r.IsDayOff && r.ShiftKind == null);
        absent.Anomalies.Should().BeEmpty("a day off has no punches to be missing");
    }

    [Fact]
    public async Task An_absent_day_with_times_on_it_is_refused()
    {
        var f = await new DtrFixture().SeedAsync();

        var result = await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a") with { Absent = true }]);

        result.Errors.Should().ContainSingle(e => e.ExternalId == "a" && e.Error.Contains("absent"));
    }

    [Fact]
    public void The_message_types_are_the_ones_HRIS_publishes_and_reads()
    {
        // MassTransit routes by these full names; renaming or moving them would silently stop attendance.
        typeof(ClientPortalAttendanceUpserted).FullName.Should().Be("Onepunch.Common.Lib.DTO.ClientPortalAttendanceUpserted");
        typeof(ClientPortalAttendanceRemoved).FullName.Should().Be("Onepunch.Common.Lib.DTO.ClientPortalAttendanceRemoved");
        typeof(ClientPortalAttendanceResult).FullName.Should().Be("Onepunch.Common.Lib.DTO.ClientPortalAttendanceResult");
    }
}
