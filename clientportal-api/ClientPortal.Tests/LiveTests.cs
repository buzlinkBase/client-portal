using ClientPortal.Api.Security;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Core.Services;
using ClientPortal.Core.Services.Dtr;
using ClientPortal.Domain.Entities;
using ClientPortal.Infrastructure;
using ClientPortal.Infrastructure.Contracts;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Net.Http.Json;
using Moq;
using Onepunch.Common.Lib.DTO;
using MassTransit;

namespace ClientPortal.Tests;

/// <summary>Stands in for both halves of the live line: what the services announce, and what a browser connected to this instance would receive.</summary>
public sealed class RecordingLive : ILiveEvents, ILivePush
{
    public List<(Guid ClientId, string Reason)> AccessChanges { get; } = [];
    public List<(Guid ClientId, Guid NotificationId)> Notifications { get; } = [];
    public List<(string Target, Guid Id, string Method)> Pushed { get; } = [];
    public bool Fail { get; set; }

    public Task ClientAccessChangedAsync(Guid clientId, string reason, CancellationToken ct = default)
    {
        if (Fail) throw new InvalidOperationException("bus down");
        AccessChanges.Add((clientId, reason));
        return Task.CompletedTask;
    }

    public Task NotificationAddedAsync(Guid clientId, Guid notificationId, CancellationToken ct = default)
    {
        if (Fail) throw new InvalidOperationException("bus down");
        Notifications.Add((clientId, notificationId));
        return Task.CompletedTask;
    }

    public List<Guid> AttendanceUpdates { get; } = [];

    public Task AttendanceUpdatedAsync(Guid clientId, CancellationToken ct = default)
    {
        if (Fail) throw new InvalidOperationException("bus down");
        AttendanceUpdates.Add(clientId);
        return Task.CompletedTask;
    }

    public Task SendToUserAsync(Guid accountId, string method, object payload, CancellationToken ct = default)
    {
        Pushed.Add(("user", accountId, method));
        return Task.CompletedTask;
    }

    public Task SendToClientAsync(Guid clientId, string method, object payload, CancellationToken ct = default)
    {
        Pushed.Add(("client", clientId, method));
        return Task.CompletedTask;
    }
}

public class HubTicketTests
{
    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static HubTickets Tickets(Clock clock, string key = "test-key-1") => new(Options.Create(new HubSettings { TicketKey = key, TicketSeconds = 60 }), clock);

    [Fact]
    public void A_ticket_gives_back_who_it_was_issued_to()
    {
        var tickets = Tickets(new Clock(DateTimeOffset.UtcNow));
        var who = new HubIdentity(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        tickets.TryRead(tickets.Issue(who), out var read).Should().BeTrue();

        read.Should().Be(who);
    }

    [Fact]
    public void A_ticket_that_was_changed_or_signed_with_another_key_is_refused()
    {
        var clock = new Clock(DateTimeOffset.UtcNow);
        var ticket = Tickets(clock).Issue(new HubIdentity(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));
        var parts = ticket.Split('.');
        var swapped = $"{parts[0]}.{Tickets(clock).Issue(new HubIdentity(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid())).Split('.')[1]}.{parts[2]}";

        Tickets(clock).TryRead(swapped, out _).Should().BeFalse("the payload was replaced under the original signature");
        Tickets(clock, "another-key").TryRead(ticket, out _).Should().BeFalse();
        Tickets(clock).TryRead("garbage", out _).Should().BeFalse();
        Tickets(clock).TryRead(null, out _).Should().BeFalse();
    }

    [Fact]
    public void A_ticket_stops_working_after_its_lifetime()
    {
        var clock = new Clock(DateTimeOffset.UtcNow);
        var tickets = Tickets(clock);
        var ticket = tickets.Issue(new HubIdentity(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));

        clock.Now = clock.Now.AddSeconds(30);
        tickets.TryRead(ticket, out _).Should().BeTrue();

        clock.Now = clock.Now.AddSeconds(120);
        tickets.TryRead(ticket, out _).Should().BeFalse();
    }
}

public class NotificationTests
{
    private static async Task<(Fixture F, RecordingLive Live, NotificationService Service, Client Client, Actor Member, Actor Other)> SetUpAsync()
    {
        var f = new Fixture();
        var live = new RecordingLive();
        var service = new NotificationService(f.Db, live, TimeProvider.System);
        var (client, admin, _) = await f.NewClientAsync();
        var member = f.Member(client, admin, Permissions.InvoicesView, Permissions.NoticesView);
        var other = f.Member(client, admin);
        return (f, live, service, client, member, other);
    }

    [Fact]
    public async Task A_notification_is_listed_unread_to_people_who_may_see_it_and_marking_it_read_clears_it()
    {
        var (f, live, service, client, member, _) = await SetUpAsync();

        await service.NotifyClientAsync(f.AgencyId, client.Id, "invoice.issued", "Invoice INV-1 was issued", "Total 100.00", "/invoices/x", Permissions.InvoicesView, Guid.NewGuid());

        var list = await service.ListAsync(member, 30);
        list.Unread.Should().Be(1);
        list.Items.Should().ContainSingle().Which.Should().Match<NotificationDto>(n => n.Title == "Invoice INV-1 was issued" && !n.Read && n.Link == "/invoices/x");
        live.Notifications.Should().ContainSingle().Which.ClientId.Should().Be(client.Id);

        await service.MarkReadAsync(member, null);
        var after = await service.ListAsync(member, 30);
        after.Unread.Should().Be(0);
        after.Items.Single().Read.Should().BeTrue();

        await service.MarkReadAsync(member, null); // marking again is harmless
        (await f.Db.NotificationReads.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Reading_is_per_person_and_ids_outside_what_you_can_see_are_ignored()
    {
        var (f, _, service, client, member, _) = await SetUpAsync();
        var otherPerson = new Actor(f.AgencyId, client.Id, Guid.NewGuid(), "Else", false, false, new HashSet<string> { Permissions.InvoicesView });
        await service.NotifyClientAsync(f.AgencyId, client.Id, "invoice.issued", "One", null, null, Permissions.InvoicesView, null);
        var hidden = await f.Db.Notifications.AddAsync(new PortalNotification
        {
            AgencyId = f.AgencyId, ClientId = client.Id, Type = "x", Title = "Needs more", RequiredPermission = Permissions.RolesManage, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        });
        await f.Db.SaveChangesAsync();

        await service.MarkReadAsync(member, [hidden.Entity.Id]);

        (await f.Db.NotificationReads.CountAsync()).Should().Be(0, "they can't see that notification, so they can't have read it");
        await service.MarkReadAsync(member, null);
        (await service.ListAsync(otherPerson, 30)).Unread.Should().Be(1, "someone else reading doesn't mark it for you");
    }

    [Fact]
    public async Task People_without_the_needed_permission_and_other_clients_do_not_see_it()
    {
        var (f, _, service, client, member, other) = await SetUpAsync();
        var (otherClient, otherAdmin, _) = await f.NewClientAsync("ZZZ");
        await service.NotifyClientAsync(f.AgencyId, client.Id, "invoice.issued", "Invoice", null, null, Permissions.InvoicesView, null);
        await service.NotifyClientAsync(f.AgencyId, otherClient.Id, "invoice.issued", "Theirs", null, null, Permissions.InvoicesView, null);
        await service.NotifyClientAsync(f.AgencyId, client.Id, "notice.posted", "For everyone", null, null, null, null);

        (await service.ListAsync(other, 30)).Items.Select(n => n.Title).Should().Equal("For everyone");
        (await service.ListAsync(member, 30)).Items.Select(n => n.Title).Should().BeEquivalentTo("Invoice", "For everyone");
        var inOther = f.Member(otherClient, otherAdmin, Permissions.InvoicesView);
        (await service.ListAsync(inOther, 30)).Items.Select(n => n.Title).Should().Equal("Theirs");
    }

    [Fact]
    public async Task Agency_staff_have_no_bell_and_a_failed_live_signal_never_fails_the_caller()
    {
        var (f, live, service, client, member, _) = await SetUpAsync();

        var act = () => service.ListAsync(f.AgencyActor, 30);
        (await act.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);

        live.Fail = true;
        await service.NotifyClientAsync(f.AgencyId, client.Id, "notice.posted", "Still saved", null, null, null, null);
        (await service.ListAsync(member, 30)).Items.Should().ContainSingle().Which.Title.Should().Be("Still saved");
    }

    [Fact]
    public async Task Issuing_an_invoice_notifies_the_clients_people()
    {
        var f = await new BillingFixture().SetUpAsync();

        var invoice = await f.IssuedInvoiceAsync();

        var row = await f.Db.Notifications.SingleAsync();
        row.ClientId.Should().Be(f.Client.Id);
        row.Type.Should().Be("invoice.issued");
        row.RequiredPermission.Should().Be(Permissions.InvoicesView);
        row.Link.Should().Be($"/invoices/{invoice.Summary.Id}");
        f.Live.Notifications.Should().ContainSingle();
    }

    [Fact]
    public async Task A_notice_that_is_live_notifies_the_client_but_a_scheduled_one_does_not()
    {
        var f = await new OpsFixture().ReadyAsync();

        await f.Notices.CreateAsync(f.Ops, new NoticeRequest(f.Client.Id, "Holiday schedule", "Closed Monday", false, null, null));
        (await f.Db.Notifications.CountAsync(n => n.Type == "notice.posted")).Should().Be(1);

        await f.Notices.CreateAsync(f.Ops, new NoticeRequest(f.Client.Id, "Later", "Next month", false, DateTime.UtcNow.AddDays(5), null));
        (await f.Db.Notifications.CountAsync(n => n.Type == "notice.posted")).Should().Be(1, "it goes live later, and nothing wakes at that time");
    }
}

public class NotificationMaintenanceTests
{
    private static async Task<(Fixture F, NotificationMaintenance Maintenance, Client Client)> SetUpAsync(int retentionDays = 90)
    {
        var f = new Fixture();
        var (client, _, _) = await f.NewClientAsync();
        var service = new NotificationService(f.Db, new RecordingLive(), TimeProvider.System);
        var maintenance = new NotificationMaintenance(f.Db, service, Options.Create(new PortalSettings { NotificationRetentionDays = retentionDays }), TimeProvider.System);
        return (f, maintenance, client);
    }

    private static Notice NoticeAt(Fixture f, Guid? clientId, DateTime publishAt, DateTime? expiresAt = null) => new()
    {
        AgencyId = f.AgencyId, ClientId = clientId, Title = "Scheduled", Body = "Body", PublishAt = publishAt, ExpiresAt = expiresAt,
        CreatedBy = "Ops", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
    };

    [Fact]
    public async Task A_scheduled_notice_is_announced_once_its_time_has_come_and_only_once()
    {
        var (f, maintenance, client) = await SetUpAsync();
        var notice = NoticeAt(f, client.Id, DateTime.UtcNow.AddHours(2));
        f.Db.Notices.Add(notice);
        await f.Db.SaveChangesAsync();

        (await maintenance.AnnounceDueNoticesAsync()).Should().Be(0, "it isn't live yet");

        notice.PublishAt = DateTime.UtcNow.AddMinutes(-1);
        await f.Db.SaveChangesAsync();
        (await maintenance.AnnounceDueNoticesAsync()).Should().Be(1);
        (await maintenance.AnnounceDueNoticesAsync()).Should().Be(0, "it was already announced");

        var row = await f.Db.Notifications.SingleAsync();
        row.Type.Should().Be("notice.posted");
        row.EntityId.Should().Be(notice.Id);
        row.RequiredPermission.Should().Be(Permissions.NoticesView);
    }

    [Fact]
    public async Task A_notice_for_all_clients_reaches_each_active_client_and_stale_or_expired_ones_are_skipped()
    {
        var (f, maintenance, client) = await SetUpAsync();
        var (second, _, _) = await f.NewClientAsync("TWO");
        await f.Agency.SetActiveAsync(f.AgencyActor, (await f.NewClientAsync("OFF")).Client.Id, false);
        f.Db.Notices.Add(NoticeAt(f, null, DateTime.UtcNow.AddMinutes(-5)));
        f.Db.Notices.Add(NoticeAt(f, client.Id, DateTime.UtcNow.AddDays(-30)));
        f.Db.Notices.Add(NoticeAt(f, client.Id, DateTime.UtcNow.AddHours(-2), expiresAt: DateTime.UtcNow.AddHours(-1)));
        await f.Db.SaveChangesAsync();

        (await maintenance.AnnounceDueNoticesAsync()).Should().Be(2);

        (await f.Db.Notifications.Select(n => n.ClientId).ToListAsync()).Should().BeEquivalentTo([client.Id, second.Id]);
    }

    [Fact]
    public async Task A_notice_that_was_already_announced_when_it_went_up_is_not_announced_again()
    {
        var (f, maintenance, client) = await SetUpAsync();
        var notice = NoticeAt(f, client.Id, DateTime.UtcNow.AddMinutes(-1));
        f.Db.Notices.Add(notice);
        await f.Db.SaveChangesAsync();
        await new NotificationService(f.Db, new RecordingLive(), TimeProvider.System)
            .NotifyClientAsync(f.AgencyId, client.Id, "notice.posted", "Scheduled", null, "/notices", Permissions.NoticesView, notice.Id);

        (await maintenance.AnnounceDueNoticesAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Old_notifications_and_who_read_them_are_deleted_and_recent_ones_stay()
    {
        var (f, maintenance, client) = await SetUpAsync(retentionDays: 30);
        var old = new PortalNotification { AgencyId = f.AgencyId, ClientId = client.Id, Type = "x", Title = "Old", CreatedAt = DateTime.UtcNow.AddDays(-40), UpdatedAt = DateTime.UtcNow };
        var recent = new PortalNotification { AgencyId = f.AgencyId, ClientId = client.Id, Type = "x", Title = "Recent", CreatedAt = DateTime.UtcNow.AddDays(-2), UpdatedAt = DateTime.UtcNow };
        f.Db.Notifications.AddRange(old, recent);
        f.Db.NotificationReads.AddRange(
            new PortalNotificationRead { AgencyId = f.AgencyId, NotificationId = old.Id, UserId = Guid.NewGuid(), ReadAt = DateTime.UtcNow },
            new PortalNotificationRead { AgencyId = f.AgencyId, NotificationId = recent.Id, UserId = Guid.NewGuid(), ReadAt = DateTime.UtcNow });
        await f.Db.SaveChangesAsync();

        (await maintenance.PurgeOldAsync()).Should().Be(1);

        (await f.Db.Notifications.Select(n => n.Title).ToListAsync()).Should().Equal("Recent");
        (await f.Db.NotificationReads.CountAsync()).Should().Be(1);
        (await maintenance.PurgeOldAsync()).Should().Be(0);
    }
}

public class ClientChoiceTests
{
    private const string Password = "Passw0rd!long";

    /// <summary>Someone who works in two clients: admin of A, invited to B too.</summary>
    private static async Task<(Fixture F, Client A, Client B)> InTwoClientsAsync()
    {
        var f = new Fixture();
        var (clientA, _, adminA) = await f.NewClientAsync("AAA");
        var (clientB, _, adminB) = await f.NewClientAsync("BBB");
        await f.InviteAndAcceptAsync(adminA, "both@x.test", f.Tenant.RoleId("Client Executive"));
        await f.Users.InviteAsync(adminB, null, new InviteUserRequest("both@x.test", "Both", [f.Tenant.RoleId("Finance Manager")], null, false));
        var accept = () => f.Auth.AcceptInviteAsync(new AcceptInviteRequest(f.Tenant.LastToken, null), null);
        await accept.Should().ThrowAsync<PortalException>(); // they already have a login; accepting only adds access
        return (f, clientA, clientB);
    }

    [Fact]
    public async Task A_preferred_client_is_used_when_they_still_belong_to_it_and_never_blocks_sign_in_otherwise()
    {
        var (f, clientA, clientB) = await InTwoClientsAsync();

        var preferred = await f.Auth.LoginAsync(new LoginRequest("both@x.test", Password, null, clientB.Id), null);
        var stale = await f.Auth.LoginAsync(new LoginRequest("both@x.test", Password, null, Guid.NewGuid()), null);
        var none = await f.Auth.LoginAsync(new LoginRequest("both@x.test", Password), null);

        preferred.User.ClientId.Should().Be(clientB.Id);
        stale.User.ClientId.Should().Be(clientA.Id, "a hint for a client they don't belong to is ignored, not an error");
        none.User.ClientId.Should().Be(clientA.Id);
    }

    [Fact]
    public async Task An_explicit_client_they_do_not_belong_to_is_still_refused_even_with_a_preference()
    {
        var (f, _, clientB) = await InTwoClientsAsync();

        var act = () => f.Auth.LoginAsync(new LoginRequest("both@x.test", Password, Guid.NewGuid(), clientB.Id), null);

        (await act.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
    }

    [Fact]
    public async Task When_the_client_someone_is_working_in_is_switched_off_a_refresh_moves_them_to_their_other_client()
    {
        var (f, clientA, clientB) = await InTwoClientsAsync();
        var login = await f.Auth.LoginAsync(new LoginRequest("both@x.test", Password, clientA.Id), null);
        await f.Agency.SetActiveAsync(f.AgencyActor, clientA.Id, false);

        var next = await f.Auth.RefreshAsync(new RefreshRequest(login.RefreshToken, clientA.Id));

        next.User.ClientId.Should().Be(clientB.Id);
        next.Clients!.Select(c => c.Id).Should().Equal(clientB.Id);
    }

    [Fact]
    public async Task With_no_client_left_a_refresh_still_ends_the_session()
    {
        var f = new Fixture();
        var (client, _, _) = await f.NewClientAsync();
        var login = await f.Auth.LoginAsync(new LoginRequest("admin@LGU.test", Password), null);
        await f.Agency.SetActiveAsync(f.AgencyActor, client.Id, false);

        var act = () => f.Auth.RefreshAsync(new RefreshRequest(login.RefreshToken, client.Id));

        (await act.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(401);
    }
}

public class DtrNotificationTests
{
    [Fact]
    public async Task Verifying_a_period_asks_the_clients_reviewers_to_sign_off_and_reopening_it_tells_them()
    {
        var f = await new DtrFixture().SeedAsync();
        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a")]);
        var clock = TimeProvider.System;
        var live = new RecordingLive();
        var periods = new DtrPeriodService(f.Db, new ActivityRecorder(f.Db, clock), clock, new NotificationService(f.Db, live, clock));

        var period = await periods.VerifyAsync(f.AgencyActor, new VerifyPeriodRequest(f.Client.Id, DtrFixture.Day, DtrFixture.Day, null));

        var asked = await f.Db.Notifications.SingleAsync();
        asked.Type.Should().Be("dtr.verified");
        asked.ClientId.Should().Be(f.Client.Id);
        asked.RequiredPermission.Should().Be(Permissions.TimeLogsSignoff);
        asked.EntityId.Should().Be(period.Id);

        await periods.ReopenAsync(f.AgencyActor, period.Id);

        (await f.Db.Notifications.OrderBy(n => n.CreatedAt).Select(n => n.Type).ToListAsync()).Should().Equal("dtr.verified", "dtr.reopened");
        live.Notifications.Should().HaveCount(2);
    }

    [Fact]
    public async Task Only_people_who_may_sign_off_hear_that_a_period_is_ready()
    {
        var f = await new DtrFixture().SeedAsync();
        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a")]);
        var clock = TimeProvider.System;
        var notifications = new NotificationService(f.Db, new RecordingLive(), clock);
        var periods = new DtrPeriodService(f.Db, new ActivityRecorder(f.Db, clock), clock, notifications);
        await periods.VerifyAsync(f.AgencyActor, new VerifyPeriodRequest(f.Client.Id, DtrFixture.Day, DtrFixture.Day, null));

        (await notifications.ListAsync(f.Reviewer(Permissions.TimeLogsSignoff), 30)).Items.Should().ContainSingle();
        (await notifications.ListAsync(f.Reviewer(Permissions.TimeLogsView), 30)).Items.Should().BeEmpty();
    }
}

public class RemoveUserTests
{
    [Fact]
    public async Task A_client_admin_removes_someone_who_loses_access_to_that_client_and_stops_being_listed()
    {
        var f = new Fixture();
        var (client, _, admin) = await f.NewClientAsync();
        var invited = await f.InviteAndAcceptAsync(admin, "b@lgu.test", f.Tenant.RoleId("Client Executive"));
        var account = f.Identity.AccountOf("b@lgu.test")!.Value;
        (await f.Resolver.ResolveAsync(account, client.Id, "b@lgu.test", null)).Should().NotBeNull();

        await f.Users.RemoveAsync(admin, invited.Id);

        f.Tenant.IsMember(account, client.Id).Should().BeFalse();
        (await f.Resolver.ResolveAsync(account, client.Id, "b@lgu.test", null)).Should().BeNull("their access went with the membership, at once");
        (await f.Users.ListAsync(admin, null)).Select(u => u.Email).Should().NotContain("b@lgu.test");
        (await f.Db.Users.AnyAsync(u => u.Id == invited.Id)).Should().BeTrue("their row stays, as it is their id in what they already did here");
        (await f.Db.Activity.AnyAsync(a => a.Action == "user.removed")).Should().BeTrue();
    }

    [Fact]
    public async Task Removing_someone_does_not_touch_their_other_client_and_inviting_them_again_works()
    {
        var f = new Fixture();
        var (clientA, _, adminA) = await f.NewClientAsync("AAA");
        var (clientB, _, adminB) = await f.NewClientAsync("BBB");
        var exec = f.Tenant.RoleId("Client Executive");
        var inA = await f.InviteAndAcceptAsync(adminA, "both@x.test", exec);
        await f.Users.InviteAsync(adminB, null, new InviteUserRequest("both@x.test", "Both", [exec], null, false));
        var accept = () => f.Auth.AcceptInviteAsync(new AcceptInviteRequest(f.Tenant.LastToken, null), null);
        await accept.Should().ThrowAsync<PortalException>(); // they already have a login; accepting only adds access
        var account = f.Identity.AccountOf("both@x.test")!.Value;

        await f.Users.RemoveAsync(adminA, inA.Id);

        f.Tenant.IsMember(account, clientA.Id).Should().BeFalse();
        f.Tenant.IsMember(account, clientB.Id).Should().BeTrue();
        await f.Users.InviteAsync(adminA, null, new InviteUserRequest("both@x.test", "Both", [exec], null, false));
        (await f.Users.ListAsync(adminA, null)).Should().Contain(u => u.Email == "both@x.test" && u.InvitePending);
    }

    [Fact]
    public async Task Someone_with_only_user_management_cannot_remove_a_client_admin_and_nobody_removes_themselves()
    {
        var f = new Fixture();
        var (client, adminUser, admin) = await f.NewClientAsync();
        var manager = await f.Roles.CreateAsync(admin, null, new RoleRequest("Manager", null, [Permissions.UsersView, Permissions.UsersManage]));
        await f.InviteAndAcceptAsync(admin, "m@lgu.test", manager.Id);
        var managerActor = await f.ActorOfAsync(client, "m@lgu.test");

        var act = () => f.Users.RemoveAsync(managerActor, adminUser.Id);
        (await act.Should().ThrowAsync<PortalException>()).Which.Message.Should().Contain("can't change");

        var self = () => f.Users.RemoveAsync(managerActor, managerActor.UserId!.Value);
        (await self.Should().ThrowAsync<PortalException>()).Which.Message.Should().Contain("yourself");
    }

    [Fact]
    public async Task Someone_who_has_not_accepted_is_revoked_not_removed()
    {
        var f = new Fixture();
        var (_, _, admin) = await f.NewClientAsync();
        var pending = await f.Users.InviteAsync(admin, null, new InviteUserRequest("p@lgu.test", "P", [f.Tenant.RoleId("Client Executive")], null, false));

        var act = () => f.Users.RemoveAsync(admin, pending.Id);

        (await act.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(409);
    }
}

public class SuspendedClientUserListTests
{
    [Fact]
    public async Task While_a_client_is_off_the_list_tells_revoked_on_their_own_apart_from_blocked_by_the_client()
    {
        var f = new Fixture();
        var (client, _, admin) = await f.NewClientAsync();
        var exec = f.Tenant.RoleId("Client Executive");
        var other = await f.InviteAndAcceptAsync(admin, "b@lgu.test", exec);
        await f.Users.SetActiveAsync(admin, other.Id, false);
        await f.Agency.SetActiveAsync(f.AgencyActor, client.Id, false);

        var users = await f.Users.ListAsync(f.AgencyActor, client.Id);

        users.Should().OnlyContain(u => !u.IsActive, "the whole client is off");
        users.Single(u => u.Email == "b@lgu.test").RevokedIndividually.Should().BeTrue();
        users.Single(u => u.Email != "b@lgu.test").RevokedIndividually.Should().BeFalse("they are only blocked by the client being off");
    }
}

/// <summary>The real host: a browser's way in to the live hub, from the ticket the web app's server fetches to the hub's own answer.</summary>
public class LiveHubPipelineTests(PortalFactory factory) : IClassFixture<PortalFactory>
{
    private readonly HttpClient _http = factory.CreateClient();

    private static HttpRequestMessage Post(string url, string? bearer = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url);
        if (bearer is not null)
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", bearer);
        return request;
    }

    [Fact]
    public async Task A_client_user_gets_a_ticket_that_opens_the_hub_and_nothing_else_does()
    {
        var (_, access, _) = await factory.SignedInClientAdminAsync(_http, "HUB");

        var issued = await _http.SendAsync(Post("/api/v1/notifications/hub-ticket", access));
        issued.StatusCode.Should().Be(System.Net.HttpStatusCode.OK);
        var ticket = (await issued.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("data").GetProperty("ticket").GetString()!;

        (await _http.SendAsync(Post($"/hubs/portal/negotiate?negotiateVersion=1&access_token={Uri.EscapeDataString(ticket)}"))).StatusCode
            .Should().Be(System.Net.HttpStatusCode.OK);
        (await _http.SendAsync(Post("/hubs/portal/negotiate?negotiateVersion=1"))).StatusCode.Should().Be(System.Net.HttpStatusCode.Unauthorized);
        (await _http.SendAsync(Post("/hubs/portal/negotiate?negotiateVersion=1&access_token=garbage"))).StatusCode.Should().Be(System.Net.HttpStatusCode.Unauthorized);
        // The portal's own access token is not a ticket, and a ticket is not a bearer token for the API.
        (await _http.SendAsync(Post($"/hubs/portal/negotiate?negotiateVersion=1&access_token={Uri.EscapeDataString(access)}"))).StatusCode
            .Should().Be(System.Net.HttpStatusCode.Unauthorized);
        (await _http.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/api/v1/users") { Headers = { Authorization = new("Bearer", ticket) } })).StatusCode
            .Should().Be(System.Net.HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_hris_app_may_call_the_api_with_credentials_but_other_origins_may_not()
    {
        // The HRIS's HTTP client always sends credentials; the browser then needs Access-Control-Allow-Credentials on the preflight and rejects
        // everything otherwise (which the HRIS shows as the portal service being unreachable).
        HttpRequestMessage Preflight(string origin)
        {
            var request = new HttpRequestMessage(HttpMethod.Options, "/api/v1/clients");
            request.Headers.Add("Origin", origin);
            request.Headers.Add("Access-Control-Request-Method", "GET");
            request.Headers.Add("Access-Control-Request-Headers", "authorization,content-type");
            return request;
        }

        var allowed = await _http.SendAsync(Preflight("https://portal.example.test"));
        allowed.Headers.GetValues("Access-Control-Allow-Origin").Should().Equal("https://portal.example.test");
        allowed.Headers.GetValues("Access-Control-Allow-Credentials").Should().Equal("true");

        var stranger = await _http.SendAsync(Preflight("https://evil.example.test"));
        stranger.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
        stranger.Headers.Contains("Access-Control-Allow-Credentials").Should().BeFalse();
    }

    [Fact]
    public async Task Agency_staff_get_no_ticket_and_anonymous_callers_get_no_bell()
    {
        (await _http.SendAsync(Post("/api/v1/notifications/hub-ticket", factory.AgencyToken()))).StatusCode.Should().Be(System.Net.HttpStatusCode.Forbidden);
        (await _http.SendAsync(Post("/api/v1/notifications/hub-ticket"))).StatusCode.Should().Be(System.Net.HttpStatusCode.Unauthorized);
        (await _http.GetAsync("/api/v1/notifications")).StatusCode.Should().Be(System.Net.HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_bell_lists_what_was_announced_for_the_signed_in_clients_user()
    {
        var (clientId, access, _) = await factory.SignedInClientAdminAsync(_http, "BEL");
        await factory.WithScopeAsync(async sp =>
        {
            await sp.GetRequiredService<INotificationService>().NotifyClientAsync(factory.AgencyId, clientId, "notice.posted", "Welcome", null, "/notices", null, null);
            return 0;
        });

        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/notifications") { Headers = { Authorization = new("Bearer", access) } };
        var data = (await (await _http.SendAsync(request)).Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("data");

        data.GetProperty("unread").GetInt32().Should().Be(1);
        data.GetProperty("items")[0].GetProperty("title").GetString().Should().Be("Welcome");
    }
}

public class LivePushConsumerTests
{
    private static ConsumeContext<T> Context<T>(T message) where T : class
    {
        var context = new Mock<ConsumeContext<T>>();
        context.SetupGet(c => c.Message).Returns(message);
        context.SetupGet(c => c.CancellationToken).Returns(CancellationToken.None);
        return context.Object;
    }

    [Fact]
    public async Task A_membership_change_drops_what_was_remembered_and_tells_that_persons_browsers()
    {
        var cache = new ClientAccessCache(new MemoryCache(new MemoryCacheOptions()));
        var live = new RecordingLive();
        var account = Guid.NewGuid();
        var clientId = Guid.NewGuid();
        cache.Set(account, clientId, new ClientAccessInfo(clientId, "C", Guid.NewGuid(), "Active", [], []));
        cache.TryGet(account, clientId, out _).Should().BeTrue();

        await new LivePushConsumer(cache, live).Consume(Context(new ClientMembershipChanged { UserId = account, ClientEntityId = clientId, ChangeType = "StatusChanged" }));

        cache.TryGet(account, clientId, out _).Should().BeFalse();
        live.Pushed.Should().ContainSingle().Which.Should().Be(("user", account, LiveSignals.AccessChanged));
    }

    [Fact]
    public async Task A_client_being_switched_off_tells_every_browser_of_that_client()
    {
        var cache = new ClientAccessCache(new MemoryCache(new MemoryCacheOptions()));
        var live = new RecordingLive();
        var account = Guid.NewGuid();
        var clientId = Guid.NewGuid();
        cache.Set(account, clientId, new ClientAccessInfo(clientId, "C", Guid.NewGuid(), "Active", [], []));

        await new LivePushConsumer(cache, live).Consume(Context(new ClientAccessChanged { ClientId = clientId, Reason = "deactivated" }));

        cache.TryGet(account, clientId, out _).Should().BeFalse("every answer remembered for the client is unreachable now");
        live.Pushed.Should().ContainSingle().Which.Should().Be(("client", clientId, LiveSignals.AccessChanged));
    }

    [Fact]
    public async Task A_new_notification_is_pushed_to_the_clients_browsers()
    {
        var live = new RecordingLive();
        var clientId = Guid.NewGuid();

        await new LivePushConsumer(new ClientAccessCache(new MemoryCache(new MemoryCacheOptions())), live)
            .Consume(Context(new PortalNotificationAdded { ClientId = clientId, NotificationId = Guid.NewGuid() }));

        live.Pushed.Should().ContainSingle().Which.Should().Be(("client", clientId, LiveSignals.Notification));
    }

    [Fact]
    public async Task Without_a_bus_the_signals_go_straight_to_this_instances_browsers()
    {
        var cache = new ClientAccessCache(new MemoryCache(new MemoryCacheOptions()));
        var live = new RecordingLive();
        var clientId = Guid.NewGuid();

        var direct = new DirectLiveEvents(cache, live);
        await direct.ClientAccessChangedAsync(clientId, "deactivated");
        await direct.NotificationAddedAsync(clientId, Guid.NewGuid());

        live.Pushed.Select(p => p.Method).Should().Equal(LiveSignals.AccessChanged, LiveSignals.Notification);
    }
}

public class ClientSwitchAnnouncementTests
{
    [Fact]
    public async Task Switching_a_client_off_or_on_announces_it_to_open_browsers()
    {
        var f = new Fixture();
        var live = new RecordingLive();
        var agency = new AgencyClientService(f.Db, f.Tenant, f.Cache, new ActivityRecorder(f.Db, TimeProvider.System), TimeProvider.System, live);
        var (client, _, _) = await f.NewClientAsync();

        await agency.SetActiveAsync(f.AgencyActor, client.Id, false);
        await agency.SetActiveAsync(f.AgencyActor, client.Id, true);

        live.AccessChanges.Should().Equal((client.Id, "deactivated"), (client.Id, "activated"));
    }

    [Fact]
    public async Task Changing_a_clients_sections_announces_it_so_open_browsers_pick_up_the_new_menu()
    {
        var f = new Fixture();
        var live = new RecordingLive();
        var agency = new AgencyClientService(f.Db, f.Tenant, f.Cache, new ActivityRecorder(f.Db, TimeProvider.System), TimeProvider.System, live);
        var (client, _, _) = await f.NewClientAsync();

        await agency.SetModulesAsync(f.AgencyActor, client.Id, new SetModulesRequest(new Dictionary<PortalModule, bool> { [PortalModule.Invoicing] = false }));

        live.AccessChanges.Should().ContainSingle().Which.Should().Be((client.Id, "modules-changed"));
    }

    [Fact]
    public async Task A_failed_announcement_does_not_undo_a_change_to_a_clients_sections()
    {
        var f = new Fixture();
        var live = new RecordingLive { Fail = true };
        var agency = new AgencyClientService(f.Db, f.Tenant, f.Cache, new ActivityRecorder(f.Db, TimeProvider.System), TimeProvider.System, live);
        var (client, _, _) = await f.NewClientAsync();

        var modules = await agency.SetModulesAsync(f.AgencyActor, client.Id, new SetModulesRequest(new Dictionary<PortalModule, bool> { [PortalModule.Invoicing] = false }));

        modules[PortalModule.Invoicing].Should().BeFalse();
    }

    [Fact]
    public async Task A_client_switched_off_in_hris_is_announced_and_a_failed_announcement_does_not_undo_it()
    {
        var f = new Fixture();
        var live = new RecordingLive();
        var directory = new ClientDirectory(f.Db, f.Tenant, f.Cache, new ActivityRecorder(f.Db, TimeProvider.System), TimeProvider.System, live);
        var (client, _, _) = await f.NewClientAsync();

        await directory.ApplyHrisChangeAsync(new HrisClientChange(f.AgencyId, client.Id, "LGU", "LGU Corp", "INACTIVE", false));
        live.AccessChanges.Should().ContainSingle().Which.Should().Be((client.Id, "deactivated"));

        live.Fail = true;
        await directory.ApplyHrisChangeAsync(new HrisClientChange(f.AgencyId, client.Id, "LGU", "LGU Corp", "ACTIVE", false));
        (await f.Db.Clients.SingleAsync()).IsActive.Should().BeTrue();
    }
}
