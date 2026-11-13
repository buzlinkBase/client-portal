using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Core.Services;
using ClientPortal.Core.Services.Common;
using ClientPortal.Core.Services.Operations;
using ClientPortal.Domain.Entities;
using ClientPortal.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClientPortal.Tests;

public class OpsFixture : DtrFixture
{
    public VaultService Vault { get; }
    public NoticeService Notices { get; }
    public RatingService Ratings { get; }
    public ManpowerService Manpower { get; }
    public MemoryFileStore Files { get; } = new();
    public RecordingLive Live { get; } = new();
    public Actor Ops { get; }
    public Actor OpsViewer { get; }
    public static readonly UploadedFile Pdf = new("licence.pdf", "application/pdf", "%PDF-1.4\n%fake"u8.ToArray());

    public OpsFixture()
    {
        var clock = TimeProvider.System;
        var opts = Options.Create(new PortalSettings());
        var activity = new ActivityRecorder(Db, clock);
        Vault = new VaultService(Db, Files, activity, opts, clock);
        Notices = new NoticeService(Db, activity, clock, new NotificationService(Db, Live, clock));
        Ratings = new RatingService(Db, clock);
        Manpower = new ManpowerService(Db, activity, clock);
        Ops = Agency("Ops", AgencyPermissions.OperationsView, AgencyPermissions.OperationsManage);
        OpsViewer = Agency("Viewer", AgencyPermissions.OperationsView);
    }

    public Actor Agency(string name, params string[] permissions) =>
        new(AgencyId, null, Guid.NewGuid(), name, true, false, new HashSet<string>(), permissions.ToHashSet());

    public async Task EnableAsync(params PortalModule[] modules)
    {
        foreach (var module in modules)
            (await Db.ModuleSwitches.FirstAsync(m => m.ClientId == Client.Id && m.Module == module)).Enabled = true;
        await Db.SaveChangesAsync();
    }

    public async Task<Guid> GuardIdAsync(string externalId) => (await Db.Guards.FirstAsync(g => g.ExternalId == externalId)).Id;
    public async Task<Guid> SiteIdAsync(string externalId) => (await Db.Sites.FirstAsync(s => s.ExternalId == externalId)).Id;

    public async Task<Actor> SiteUserAsync(string siteExternalId, params string[] permissions) =>
        new(AgencyId, Client.Id, await UserWithSitesAsync(siteExternalId), "Site user", false, false, permissions.ToHashSet());

    public Actor ClientUser(params string[] permissions) =>
        new(AgencyId, Client.Id, Guid.NewGuid(), "Client user", false, false, permissions.ToHashSet());

    public static DateOnly Today => LocalClock.Today(TimeProvider.System);

    public async Task<OpsFixture> ReadyAsync()
    {
        await SeedAsync();
        // g1 works at the hall (s1), g2 at the pier (s2).
        await Ingest.UpsertDtrAsync(Ctx, [Row("a", day: Today), Row("b", site: "s2", post: "p2", guard: "g2", day: Today)]);
        return this;
    }

    public async Task<GuardDocumentDto> UploadAsync(string guardExternalId, string title, DateOnly? expires, GuardDocumentKind kind = GuardDocumentKind.License) =>
        await Vault.UploadAsync(Ops, new UploadGuardDocumentRequest(await GuardIdAsync(guardExternalId), kind, title, "LIC-1", Today.AddYears(-1), expires), Pdf);
}

public class VaultTests
{
    [Fact]
    public async Task Documents_are_flagged_by_how_close_they_are_to_expiry()
    {
        var f = await new OpsFixture().ReadyAsync();
        await f.UploadAsync("g1", "Expired licence", OpsFixture.Today.AddDays(-5));
        await f.UploadAsync("g1", "Medical", OpsFixture.Today.AddDays(30), GuardDocumentKind.MedicalCertificate);
        await f.UploadAsync("g1", "Clearance", OpsFixture.Today.AddDays(400), GuardDocumentKind.Clearance);
        await f.UploadAsync("g1", "Seminar", null, GuardDocumentKind.SafetyCredential);

        var docs = await f.Vault.ListAsync(f.OpsViewer, f.Client.Id, null);

        docs.ToDictionary(d => d.Title, d => d.Status).Should().BeEquivalentTo(
            new Dictionary<string, string> { ["Expired licence"] = "Expired", ["Medical"] = "ExpiringSoon", ["Clearance"] = "Valid", ["Seminar"] = "NoExpiry" });
        var row = (await f.Vault.GuardsAsync(f.OpsViewer, f.Client.Id)).Single(g => g.Name == "Juan Dela Cruz");
        (row.Documents, row.Expired, row.ExpiringSoon).Should().Be((4, 1, 1));
        row.NextExpiry.Should().Be(OpsFixture.Today.AddDays(-5));
    }

    [Fact]
    public async Task The_expiring_list_covers_expired_and_soon_to_expire_documents_only_for_agency_staff()
    {
        var f = await new OpsFixture().ReadyAsync();
        await f.UploadAsync("g1", "Expired", OpsFixture.Today.AddDays(-1));
        await f.UploadAsync("g2", "Soon", OpsFixture.Today.AddDays(20));
        await f.UploadAsync("g2", "Later", OpsFixture.Today.AddDays(200));

        (await f.Vault.ExpiringAsync(f.OpsViewer, null, 60)).Select(d => d.Title).Should().Equal("Expired", "Soon");
        await FluentActions.Awaiting(() => f.Vault.ExpiringAsync(f.Admin, null, 60)).Should().ThrowAsync<PortalException>();
    }

    [Fact]
    public async Task Uploads_need_the_manage_permission_a_title_a_real_file_and_a_sensible_date_range()
    {
        var f = await new OpsFixture().ReadyAsync();
        var guard = await f.GuardIdAsync("g1");

        (await FluentActions.Awaiting(() => f.Vault.UploadAsync(f.OpsViewer, new UploadGuardDocumentRequest(guard, GuardDocumentKind.License, "x", null, null, null), OpsFixture.Pdf))
            .Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
        await FluentActions.Awaiting(() => f.Vault.UploadAsync(f.Ops, new UploadGuardDocumentRequest(guard, GuardDocumentKind.License, " ", null, null, null), OpsFixture.Pdf)).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Vault.UploadAsync(f.Ops, new UploadGuardDocumentRequest(guard, GuardDocumentKind.License, "Licence", null, OpsFixture.Today, OpsFixture.Today.AddDays(-1)), OpsFixture.Pdf))
            .Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Vault.UploadAsync(f.Ops, new UploadGuardDocumentRequest(guard, GuardDocumentKind.License, "Licence", null, null, null),
            new UploadedFile("a.pdf", "application/pdf", "not a pdf"u8.ToArray()))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Vault.UploadAsync(f.Ops, new UploadGuardDocumentRequest(Guid.NewGuid(), GuardDocumentKind.License, "Licence", null, null, null), OpsFixture.Pdf)).Should().ThrowAsync<PortalException>();
    }

    [Fact]
    public async Task A_client_sees_only_guards_who_work_at_its_sites_and_admins_see_everyone()
    {
        var f = await new OpsFixture().ReadyAsync();
        await f.EnableAsync(PortalModule.DocumentVault);
        await f.UploadAsync("g1", "Hall guard licence", null);
        await f.UploadAsync("g2", "Pier guard licence", null);
        var hallUser = await f.SiteUserAsync("s1", Permissions.VaultView);

        (await f.Vault.ListAsync(hallUser, null, null)).Select(d => d.Title).Should().Equal("Hall guard licence");
        (await f.Vault.GuardsAsync(hallUser, null)).Select(g => g.Name).Should().Equal("Juan Dela Cruz");
        (await f.Vault.ListAsync(f.Admin, null, null)).Should().HaveCount(2);
    }

    [Fact]
    public async Task Clients_need_the_permission_and_the_section_switched_on_and_cannot_download_hidden_documents()
    {
        var f = await new OpsFixture().ReadyAsync();
        var pier = await f.UploadAsync("g2", "Pier guard licence", null);
        var hallUser = await f.SiteUserAsync("s1", Permissions.VaultView);

        (await FluentActions.Awaiting(() => f.Vault.ListAsync(hallUser, null, null)).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);

        await f.EnableAsync(PortalModule.DocumentVault);
        (await FluentActions.Awaiting(() => f.Vault.OpenFileAsync(hallUser, pier.Id)).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(404);
        var noPermission = await f.SiteUserAsync("s1");
        (await FluentActions.Awaiting(() => f.Vault.ListAsync(noPermission, null, null)).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);

        var (content, name, type) = await f.Vault.OpenFileAsync(f.Admin with { Permissions = new HashSet<string> { Permissions.VaultView } }, pier.Id);
        (name, type).Should().Be(("licence.pdf", "application/pdf"));
        content.Length.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Another_clients_guards_and_documents_are_unreachable_and_documents_can_be_removed()
    {
        var f = await new OpsFixture().ReadyAsync();
        await f.EnableAsync(PortalModule.DocumentVault);
        var doc = await f.UploadAsync("g1", "Licence", null);
        var other = new Actor(f.AgencyId, Guid.NewGuid(), Guid.NewGuid(), "Other", false, true, new HashSet<string> { Permissions.VaultView });

        await FluentActions.Awaiting(() => f.Vault.ListAsync(other, null, null)).Should().ThrowAsync<PortalException>();
        (await FluentActions.Awaiting(() => f.Vault.DeleteAsync(f.OpsViewer, doc.Id)).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
        await f.Vault.DeleteAsync(f.Ops, doc.Id);
        (await f.Vault.ListAsync(f.OpsViewer, f.Client.Id, null)).Should().BeEmpty();
    }
}

public class NoticeTests
{
    private static NoticeRequest Notice(string title, Guid? client = null, bool pinned = false, DateTime? publish = null, DateTime? expires = null) =>
        new(client, title, "Body text", pinned, publish, expires);

    [Fact]
    public async Task Clients_see_only_live_notices_for_them_with_pinned_ones_first()
    {
        var f = await new OpsFixture().ReadyAsync();
        var now = DateTime.UtcNow;
        await f.Notices.CreateAsync(f.Ops, Notice("Holiday schedule"));
        await f.Notices.CreateAsync(f.Ops, Notice("Typhoon procedure", pinned: true));
        await f.Notices.CreateAsync(f.Ops, Notice("Next week", publish: now.AddDays(7)));
        await f.Notices.CreateAsync(f.Ops, Notice("Old", publish: now.AddDays(-10), expires: now.AddDays(-1)));
        await f.Notices.CreateAsync(f.Ops, Notice("Only for LGU", client: f.Client.Id));
        await f.Notices.CreateAsync(f.Ops, Notice("Only for someone else", client: (await OtherClientAsync(f))));
        var user = f.ClientUser(Permissions.NoticesView);

        var seen = await f.Notices.ListAsync(user);

        seen.Select(n => n.Title).Should().BeEquivalentTo(["Typhoon procedure", "Holiday schedule", "Only for LGU"]);
        seen.First().Title.Should().Be("Typhoon procedure");
        (await f.Notices.ListAsync(f.OpsViewer)).Should().HaveCount(6);
        (await f.Notices.ListAsync(f.OpsViewer)).Single(n => n.Title == "Next week").State.Should().Be("Scheduled");
    }

    private static async Task<Guid> OtherClientAsync(OpsFixture f)
    {
        var other = new Client { AgencyId = f.AgencyId, Code = "OTH", Name = "Other", IsActive = true };
        f.Db.Clients.Add(other);
        await f.Db.SaveChangesAsync();
        return other.Id;
    }

    [Fact]
    public async Task Posting_needs_the_manage_permission_a_title_a_body_and_valid_dates()
    {
        var f = await new OpsFixture().ReadyAsync();

        (await FluentActions.Awaiting(() => f.Notices.CreateAsync(f.OpsViewer, Notice("x"))).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
        await FluentActions.Awaiting(() => f.Notices.CreateAsync(f.Ops, Notice(" "))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Notices.CreateAsync(f.Ops, new NoticeRequest(null, "Title", "", false, null, null))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Notices.CreateAsync(f.Ops, Notice("T", publish: DateTime.UtcNow, expires: DateTime.UtcNow.AddDays(-1)))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Notices.CreateAsync(f.Ops, Notice("T", client: Guid.NewGuid()))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Notices.ListAsync(f.ClientUser())).Should().ThrowAsync<PortalException>();
    }

    [Fact]
    public async Task Notices_can_be_edited_and_removed()
    {
        var f = await new OpsFixture().ReadyAsync();
        var notice = await f.Notices.CreateAsync(f.Ops, Notice("First"));

        var edited = await f.Notices.UpdateAsync(f.Ops, notice.Id, Notice("Edited", pinned: true));
        edited.Title.Should().Be("Edited");
        await f.Notices.DeleteAsync(f.Ops, notice.Id);
        (await f.Notices.ListAsync(f.OpsViewer)).Should().BeEmpty();
    }
}

public class RatingTests
{
    [Fact]
    public async Task A_client_rates_its_own_site_and_rating_again_in_the_month_replaces_it()
    {
        var f = await new OpsFixture().ReadyAsync();
        await f.EnableAsync(PortalModule.Ratings);
        var user = await f.SiteUserAsync("s1", Permissions.RatingsSubmit);
        var site = await f.SiteIdAsync("s1");

        await f.Ratings.SubmitAsync(user, new SubmitRatingRequest(site, null, 3, "Late twice"));
        await f.Ratings.SubmitAsync(user, new SubmitRatingRequest(site, null, 5, "Much better"));

        (await f.Db.Ratings.CountAsync()).Should().Be(1);
        (await f.Ratings.MineAsync(user)).Should().ContainSingle(r => r.Stars == 5 && r.TargetName == "City Hall");
    }

    [Fact]
    public async Task Ratings_are_limited_to_the_users_sites_and_visible_guards_with_1_to_5_stars_and_one_target()
    {
        var f = await new OpsFixture().ReadyAsync();
        await f.EnableAsync(PortalModule.Ratings);
        var user = await f.SiteUserAsync("s1", Permissions.RatingsSubmit);
        var hall = await f.SiteIdAsync("s1");
        var pier = await f.SiteIdAsync("s2");

        await FluentActions.Awaiting(() => f.Ratings.SubmitAsync(user, new SubmitRatingRequest(pier, null, 4, null))).Should().ThrowAsync<PortalException>();
        var pierGuard = await f.GuardIdAsync("g2");
        var hallGuard = await f.GuardIdAsync("g1");
        await FluentActions.Awaiting(() => f.Ratings.SubmitAsync(user, new SubmitRatingRequest(null, pierGuard, 4, null))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Ratings.SubmitAsync(user, new SubmitRatingRequest(hall, null, 0, null))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Ratings.SubmitAsync(user, new SubmitRatingRequest(hall, null, 6, null))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Ratings.SubmitAsync(user, new SubmitRatingRequest(null, null, 4, null))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Ratings.SubmitAsync(user, new SubmitRatingRequest(hall, hallGuard, 4, null))).Should().ThrowAsync<PortalException>();
        (await f.Ratings.SubmitAsync(user, new SubmitRatingRequest(null, hallGuard, 4, null))).TargetName.Should().Be("Juan Dela Cruz");
    }

    [Fact]
    public async Task Ratings_need_the_permission_and_the_section_switched_on()
    {
        var f = await new OpsFixture().ReadyAsync();
        var site = await f.SiteIdAsync("s1");
        var user = f.ClientUser(Permissions.RatingsSubmit);
        (await FluentActions.Awaiting(() => f.Ratings.SubmitAsync(user, new SubmitRatingRequest(site, null, 4, null))).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);

        await f.EnableAsync(PortalModule.Ratings);
        await FluentActions.Awaiting(() => f.Ratings.SubmitAsync(f.ClientUser(), new SubmitRatingRequest(site, null, 4, null))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Ratings.SubmitAsync(f.OpsViewer, new SubmitRatingRequest(site, null, 4, null))).Should().ThrowAsync<PortalException>();
    }

    [Fact]
    public async Task The_scorecard_averages_per_site_and_guard_and_lists_comments_worst_first()
    {
        var f = await new OpsFixture().ReadyAsync();
        await f.EnableAsync(PortalModule.Ratings);
        var hall = await f.SiteIdAsync("s1");
        var pier = await f.SiteIdAsync("s2");
        var admin = f.Admin with { Permissions = new HashSet<string> { Permissions.RatingsSubmit } };
        var second = admin with { UserId = Guid.NewGuid(), Name = "Second admin" };

        await f.Ratings.SubmitAsync(admin, new SubmitRatingRequest(hall, null, 5, "Excellent"));
        await f.Ratings.SubmitAsync(second, new SubmitRatingRequest(hall, null, 3, null));
        await f.Ratings.SubmitAsync(admin, new SubmitRatingRequest(pier, null, 2, "Often late"));

        var card = await f.Ratings.ScorecardAsync(f.OpsViewer, null, null, null);

        card.Rows.Select(r => (r.Name, r.Average, r.Count)).Should().Equal(("Pier", 2m, 1), ("City Hall", 4m, 2));
        card.Rows.First().Months.Should().ContainSingle();
        card.Comments.Select(c => c.Comment).Should().BeEquivalentTo(["Excellent", "Often late"]);
        (await f.Ratings.ScorecardAsync(f.OpsViewer, null, "2999-01", null)).Rows.Should().BeEmpty();
        await FluentActions.Awaiting(() => f.Ratings.ScorecardAsync(f.Admin, null, null, null)).Should().ThrowAsync<PortalException>();
    }
}

public class ManpowerTests
{
    private static CreateManpowerRequest Extra(Guid site, int guards = 2, int daysAhead = 3) =>
        new(ManpowerRequestKind.ExtraGuards, site, OpsFixture.Today.AddDays(daysAhead), OpsFixture.Today.AddDays(daysAhead + 1), new TimeOnly(18, 0), new TimeOnly(23, 0), guards, false, "Town fiesta", null);

    private static async Task<(OpsFixture F, Actor User, Guid Hall)> SetupAsync()
    {
        var f = await new OpsFixture().ReadyAsync();
        await f.EnableAsync(PortalModule.Manpower);
        return (f, await f.SiteUserAsync("s1", Permissions.ManpowerRequest), await f.SiteIdAsync("s1"));
    }

    [Fact]
    public async Task A_request_goes_through_pending_to_approved_and_is_handed_to_scheduling_once()
    {
        var (f, user, hall) = await SetupAsync();

        var request = await f.Manpower.CreateAsync(user, Extra(hall));
        request.Status.Should().Be(ManpowerRequestStatus.Pending);
        (await f.Manpower.ListAsync(f.OpsViewer, null, ManpowerRequestStatus.Pending)).Should().ContainSingle();

        var approved = await f.Manpower.DecideAsync(f.Ops, request.Id, new DecideManpowerRequest(true, "Two guards assigned."));
        approved.Status.Should().Be(ManpowerRequestStatus.Approved);

        var pending = await f.Manpower.PendingDispatchAsync(f.Ctx);
        var item = pending.Should().ContainSingle().Subject;
        (item.SiteExternalId, item.ClientExternalId, item.GuardsNeeded).Should().Be(("s1", "c1", 2));
        await f.Manpower.MarkDispatchedAsync(f.Ctx, request.Id);
        (await f.Manpower.PendingDispatchAsync(f.Ctx)).Should().BeEmpty();
        (await f.Manpower.ListAsync(user, null, null)).Single().DispatchedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Declining_needs_a_note_a_decided_request_cannot_be_decided_or_cancelled_again()
    {
        var (f, user, hall) = await SetupAsync();
        var request = await f.Manpower.CreateAsync(user, Extra(hall));

        await FluentActions.Awaiting(() => f.Manpower.DecideAsync(f.Ops, request.Id, new DecideManpowerRequest(false, " "))).Should().ThrowAsync<PortalException>();
        (await f.Manpower.DecideAsync(f.Ops, request.Id, new DecideManpowerRequest(false, "No guards free that night."))).DecisionNote.Should().Be("No guards free that night.");
        (await FluentActions.Awaiting(() => f.Manpower.DecideAsync(f.Ops, request.Id, new DecideManpowerRequest(true, null))).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(409);
        (await FluentActions.Awaiting(() => f.Manpower.CancelAsync(user, request.Id)).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(409);
        (await f.Manpower.PendingDispatchAsync(f.Ctx)).Should().BeEmpty("a declined request is never sent to scheduling");
    }

    [Fact]
    public async Task A_client_can_cancel_a_pending_request_and_decisions_need_the_manage_permission()
    {
        var (f, user, hall) = await SetupAsync();
        var request = await f.Manpower.CreateAsync(user, Extra(hall));

        (await FluentActions.Awaiting(() => f.Manpower.DecideAsync(f.OpsViewer, request.Id, new DecideManpowerRequest(true, null))).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
        (await f.Manpower.CancelAsync(user, request.Id)).Status.Should().Be(ManpowerRequestStatus.Cancelled);
    }

    [Fact]
    public async Task Requests_are_validated_and_limited_to_the_users_sites()
    {
        var (f, user, hall) = await SetupAsync();
        var pier = await f.SiteIdAsync("s2");

        await FluentActions.Awaiting(() => f.Manpower.CreateAsync(user, Extra(pier))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Manpower.CreateAsync(user, Extra(hall, guards: 0))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Manpower.CreateAsync(user, Extra(hall, guards: 500))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Manpower.CreateAsync(user, Extra(hall, daysAhead: -10))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Manpower.CreateAsync(user, Extra(hall) with { ToDate = OpsFixture.Today })).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Manpower.CreateAsync(user, Extra(hall) with { EndTime = null })).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Manpower.CreateAsync(user, Extra(hall) with { Reason = " " })).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Manpower.CreateAsync(user, Extra(hall) with { Kind = ManpowerRequestKind.ScheduleChange })).Should().ThrowAsync<PortalException>();
    }

    [Fact]
    public async Task A_schedule_change_needs_details_and_can_be_permanent()
    {
        var (f, user, hall) = await SetupAsync();

        var change = await f.Manpower.CreateAsync(user, Extra(hall) with { Kind = ManpowerRequestKind.ScheduleChange, Permanent = true, Details = "Move the night shift to start at 7 pm." });

        (change.Kind, change.Permanent, change.GuardsNeeded).Should().Be((ManpowerRequestKind.ScheduleChange, true, 0));
    }

    [Fact]
    public async Task Clients_need_the_permission_and_the_section_and_cannot_see_each_others_requests()
    {
        var (f, user, hall) = await SetupAsync();
        await f.Manpower.CreateAsync(user, Extra(hall));

        (await FluentActions.Awaiting(() => f.Manpower.CreateAsync(f.ClientUser(), Extra(hall))).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
        await FluentActions.Awaiting(() => f.Manpower.CreateAsync(f.OpsViewer, Extra(hall))).Should().ThrowAsync<PortalException>();
        var other = new Actor(f.AgencyId, Guid.NewGuid(), Guid.NewGuid(), "Other", false, true, new HashSet<string> { Permissions.ManpowerRequest });
        await FluentActions.Awaiting(() => f.Manpower.ListAsync(other, null, null)).Should().ThrowAsync<PortalException>();
    }
}

public class VaultAlertTests
{
    private static VaultAlertService Alerts(OpsFixture f) => new(f.Db, f.Email, TimeProvider.System);

    [Theory]
    [InlineData(100, null)]
    [InlineData(61, null)]
    [InlineData(60, 60)]
    [InlineData(45, 60)]
    [InlineData(30, 30)]
    [InlineData(20, 30)]
    [InlineData(14, 14)]
    [InlineData(8, 14)]
    [InlineData(7, 7)]
    [InlineData(1, 7)]
    [InlineData(0, 0)]
    [InlineData(-40, 0)]
    public void A_document_reaches_the_smallest_warning_step_it_has_passed(int days, int? expected) =>
        VaultAlertService.StepFor(days).Should().Be(expected);

    [Fact]
    public async Task HR_gets_one_digest_per_warning_step_and_never_a_repeat()
    {
        var f = await new OpsFixture().ReadyAsync();
        var alerts = Alerts(f);
        await alerts.SaveAsync(f.Ops, new VaultAlertSettingsDto("hr@agency.test, boss@agency.test"));
        await f.UploadAsync("g1", "Licence <b>", OpsFixture.Today.AddDays(25));
        await f.UploadAsync("g2", "Far away", OpsFixture.Today.AddDays(300));
        f.Email.Sent.Clear();

        (await alerts.RunAlertsAsync()).Should().Be(1);
        f.Email.Sent.Select(m => m.To).Should().BeEquivalentTo(["hr@agency.test", "boss@agency.test"]);
        f.Email.Sent[0].Body.Should().Contain("Juan Dela Cruz").And.Contain("expires in 25 day(s)").And.NotContain("<b>").And.Contain("&lt;b&gt;");

        f.Email.Sent.Clear();
        (await alerts.RunAlertsAsync()).Should().Be(0, "the 30-day step was already sent");
        f.Email.Sent.Should().BeEmpty();

        // Moving the expiry closer reaches the next step, which is sent once more.
        (await f.Db.GuardDocuments.FirstAsync(d => d.Title.StartsWith("Licence"))).ExpiresOn = OpsFixture.Today.AddDays(5);
        await f.Db.SaveChangesAsync();
        (await alerts.RunAlertsAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Expired_documents_are_reported_once_and_nothing_is_sent_without_an_address()
    {
        var f = await new OpsFixture().ReadyAsync();
        var alerts = Alerts(f);
        await f.UploadAsync("g1", "Lapsed", OpsFixture.Today.AddDays(-3));
        f.Email.Sent.Clear();

        (await alerts.RunAlertsAsync()).Should().Be(0, "no HR address is set up yet");

        await alerts.SaveAsync(f.Ops, new VaultAlertSettingsDto("hr@agency.test"));
        (await alerts.RunAlertsAsync()).Should().Be(1);
        f.Email.Sent.Single().Body.Should().Contain("expired 3 day(s) ago");
        (await alerts.RunAlertsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Alert_addresses_are_validated_and_need_the_manage_permission()
    {
        var f = await new OpsFixture().ReadyAsync();
        var alerts = Alerts(f);

        await FluentActions.Awaiting(() => alerts.SaveAsync(f.Ops, new VaultAlertSettingsDto("not-an-email"))).Should().ThrowAsync<PortalException>();
        (await FluentActions.Awaiting(() => alerts.SaveAsync(f.OpsViewer, new VaultAlertSettingsDto("hr@agency.test"))).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
        (await alerts.SaveAsync(f.Ops, new VaultAlertSettingsDto(" HR@Agency.test ;boss@agency.test"))).Emails.Should().Be("hr@agency.test,boss@agency.test");
        (await alerts.GetAsync(f.OpsViewer)).Emails.Should().Contain("hr@agency.test");
    }
}

public class ManpowerDispatchTests
{
    [Fact]
    public async Task Staff_can_mark_an_approved_request_as_scheduled_but_not_a_pending_one()
    {
        var f = await new OpsFixture().ReadyAsync();
        await f.EnableAsync(PortalModule.Manpower);
        var user = await f.SiteUserAsync("s1", Permissions.ManpowerRequest);
        var hall = await f.SiteIdAsync("s1");
        var request = await f.Manpower.CreateAsync(user, new CreateManpowerRequest(ManpowerRequestKind.ExtraGuards, hall, OpsFixture.Today.AddDays(2), OpsFixture.Today.AddDays(2), null, null, 1, false, "Event", null));

        (await FluentActions.Awaiting(() => f.Manpower.DispatchAsync(f.Ops, request.Id)).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(409);
        await f.Manpower.DecideAsync(f.Ops, request.Id, new DecideManpowerRequest(true, null));
        (await FluentActions.Awaiting(() => f.Manpower.DispatchAsync(f.OpsViewer, request.Id)).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);

        (await f.Manpower.DispatchAsync(f.Ops, request.Id)).DispatchedAt.Should().NotBeNull();
        (await f.Manpower.PendingDispatchAsync(f.Ctx)).Should().BeEmpty("it no longer waits for the scheduling system");
    }
}
