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

/// <summary>HRIS is where clients are kept: the portal's copy is made on demand under HRIS's id, follows HRIS, and a client HRIS switches off loses all its users.</summary>
public class ClientDirectoryTests
{
    private static HrisClientRef Hris(Guid? id = null, string code = "cpc", string name = "Cebu Pacific Catering") => new(id ?? Guid.NewGuid(), code, name);

    private static HrisClientChange Change(Guid agency, Guid client, string status, string code = "LGU", string name = "LGU Corp", bool deleted = false) =>
        new(agency, client, code, name, status, deleted);

    [Fact]
    public async Task Inviting_for_a_client_the_portal_has_never_seen_creates_it_with_hris_id_and_switches_it_on()
    {
        var f = new Fixture();
        var hris = Hris();

        await f.Users.InviteAsync(f.AgencyActor, null, new InviteUserRequest("first@cpc.test", "First", null, null, true, hris));

        var client = await f.Db.Clients.SingleAsync();
        client.Id.Should().Be(hris.Id);
        client.ExternalId.Should().Be(hris.Id.ToString("D"));
        client.Code.Should().Be("CPC");
        client.AgencyId.Should().Be(f.AgencyId);
        client.IsActive.Should().BeTrue();
        f.Tenant.InvitationsSent.Should().Be(1);
        (await f.Db.ModuleSwitches.AnyAsync(m => m.ClientId == client.Id)).Should().BeTrue("the client is seeded like any other");
    }

    [Fact]
    public async Task A_second_invite_for_the_same_hris_client_reuses_it()
    {
        var f = new Fixture();
        var hris = Hris();

        await f.Users.InviteAsync(f.AgencyActor, null, new InviteUserRequest("one@cpc.test", "One", null, null, true, hris));
        await f.Users.InviteAsync(f.AgencyActor, null, new InviteUserRequest("two@cpc.test", "Two", null, null, true, hris));

        (await f.Db.Clients.CountAsync()).Should().Be(1);
        f.Tenant.InvitationsSent.Should().Be(2);
    }

    [Fact]
    public async Task An_invite_switches_on_a_client_that_arrived_switched_off()
    {
        var f = new Fixture();
        var hris = Hris(code: "ING", name: "Ingested");
        var ingest = new IngestionService(f.Db, TimeProvider.System);
        await ingest.UpsertClientsAsync(new IngestContext(f.AgencyId, Guid.Empty, "test"), [new ClientIngest(hris.Id.ToString("D"), "ING", "Ingested")]);
        (await f.Db.Clients.SingleAsync()).IsActive.Should().BeFalse();

        await f.Users.InviteAsync(f.AgencyActor, null, new InviteUserRequest("a@ing.test", "A", null, null, true, hris));

        var client = await f.Db.Clients.SingleAsync();
        client.IsActive.Should().BeTrue();
        f.Tenant.UpsertCalls.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task A_later_ingest_of_a_client_made_from_hris_does_not_duplicate_it()
    {
        var f = new Fixture();
        var hris = Hris();
        await f.Users.InviteAsync(f.AgencyActor, null, new InviteUserRequest("a@cpc.test", "A", null, null, true, hris));

        var result = await new IngestionService(f.Db, TimeProvider.System)
            .UpsertClientsAsync(new IngestContext(f.AgencyId, Guid.Empty, "test"), [new ClientIngest(hris.Id.ToString("D"), "CPC", "Cebu Pacific Catering Renamed")]);

        result.Errors.Should().BeEmpty();
        var client = await f.Db.Clients.SingleAsync();
        client.Name.Should().Be("Cebu Pacific Catering Renamed");
        client.IsActive.Should().BeTrue("ingest never switches a client off");
    }

    [Fact]
    public async Task A_code_already_used_by_another_client_is_refused()
    {
        var f = new Fixture();
        await f.NewClientAsync("LGU");

        var act = () => f.Users.InviteAsync(f.AgencyActor, null, new InviteUserRequest("x@lgu.test", "X", null, null, true, Hris(code: "lgu")));

        (await act.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(409);
    }

    [Fact]
    public async Task A_client_user_cannot_use_the_hris_client_to_invite()
    {
        var f = new Fixture();
        var (_, _, admin) = await f.NewClientAsync();

        var act = () => f.Users.InviteAsync(admin, null, new InviteUserRequest("x@lgu.test", "X", null, null, true, Hris()));

        (await act.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
    }

    [Fact]
    public async Task When_tenant_service_is_down_the_invite_fails_and_a_retry_introduces_the_client()
    {
        var f = new Fixture();
        var hris = Hris();
        f.Tenant.Outage = true;

        var act = () => f.Users.InviteAsync(f.AgencyActor, null, new InviteUserRequest("a@cpc.test", "A", null, null, true, hris));
        (await act.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(503);

        f.Tenant.Outage = false;
        await f.Users.InviteAsync(f.AgencyActor, null, new InviteUserRequest("a@cpc.test", "A", null, null, true, hris));

        (await f.Db.Clients.CountAsync()).Should().Be(1);
        f.Tenant.InvitationsSent.Should().Be(1);
    }

    [Fact]
    public async Task A_new_hris_client_arrives_switched_off_with_hris_id()
    {
        var f = new Fixture();
        var id = Guid.NewGuid();

        await f.Directory.ApplyHrisChangeAsync(Change(f.AgencyId, id, "ACTIVE", "NEW", "New Client"));

        var client = await f.Db.Clients.SingleAsync();
        client.Id.Should().Be(id);
        client.IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task An_hris_client_that_is_gone_or_inactive_and_unknown_is_not_created()
    {
        var f = new Fixture();

        await f.Directory.ApplyHrisChangeAsync(Change(f.AgencyId, Guid.NewGuid(), "INACTIVE"));
        await f.Directory.ApplyHrisChangeAsync(Change(f.AgencyId, Guid.NewGuid(), "ACTIVE", deleted: true));

        (await f.Db.Clients.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Renaming_in_hris_renames_the_portal_client()
    {
        var f = new Fixture();
        var (client, _, _) = await f.NewClientAsync();

        await f.Directory.ApplyHrisChangeAsync(Change(f.AgencyId, client.Id, "ACTIVE", "LGU", "Renamed Corp"));

        (await f.Db.Clients.SingleAsync()).Name.Should().Be("Renamed Corp");
    }

    [Theory]
    [InlineData("INACTIVE")]
    [InlineData("Suspended")]
    [InlineData("")]
    public async Task Any_status_but_active_in_hris_takes_every_user_off_and_active_again_brings_them_back(string status)
    {
        var f = new Fixture();
        var (client, admin, _) = await f.NewClientAsync();
        var account = admin.AuthUserId!.Value;
        (await f.Resolver.ResolveAsync(account, client.Id, "admin@lgu.test", null)).Should().NotBeNull();

        await f.Directory.ApplyHrisChangeAsync(Change(f.AgencyId, client.Id, status));

        (await f.Db.Clients.SingleAsync()).DeactivatedBy.Should().Be(ClientDeactivation.Hris);
        (await f.Resolver.ResolveAsync(account, client.Id, "admin@lgu.test", null)).Should().BeNull("every user under the client is refused");

        await f.Directory.ApplyHrisChangeAsync(Change(f.AgencyId, client.Id, "active"));

        (await f.Db.Clients.SingleAsync()).IsActive.Should().BeTrue();
        (await f.Resolver.ResolveAsync(account, client.Id, "admin@lgu.test", null)).Should().NotBeNull("restoring needs no new invitation");
    }

    [Fact]
    public async Task Deleting_a_client_in_hris_switches_it_off()
    {
        var f = new Fixture();
        var (client, admin, _) = await f.NewClientAsync();

        await f.Directory.ApplyHrisChangeAsync(Change(f.AgencyId, client.Id, "ACTIVE", deleted: true));

        (await f.Db.Clients.SingleAsync()).IsActive.Should().BeFalse();
        (await f.Resolver.ResolveAsync(admin.AuthUserId!.Value, client.Id, "admin@lgu.test", null)).Should().BeNull();
    }

    [Fact]
    public async Task An_agency_suspension_is_not_overridden_by_hris_saying_active()
    {
        var f = new Fixture();
        var (client, _, _) = await f.NewClientAsync();
        await f.Agency.SetActiveAsync(f.AgencyActor, client.Id, false);

        await f.Directory.ApplyHrisChangeAsync(Change(f.AgencyId, client.Id, "ACTIVE"));

        var stored = await f.Db.Clients.SingleAsync();
        stored.IsActive.Should().BeFalse();
        stored.DeactivatedBy.Should().Be(ClientDeactivation.Agency);
    }

    [Fact]
    public async Task A_user_revoked_on_their_own_stays_revoked_when_the_client_comes_back()
    {
        var f = new Fixture();
        var (client, admin, adminActor) = await f.NewClientAsync();
        var finance = await f.RoleIdAsync(adminActor, "Finance Manager");
        var invited = await f.InviteAndAcceptAsync(adminActor, "b@lgu.test", finance);
        var b = f.Identity.AccountOf("b@lgu.test")!.Value;
        await f.Users.SetActiveAsync(adminActor, invited.Id, false);

        await f.Directory.ApplyHrisChangeAsync(Change(f.AgencyId, client.Id, "INACTIVE"));
        await f.Directory.ApplyHrisChangeAsync(Change(f.AgencyId, client.Id, "ACTIVE"));

        (await f.Resolver.ResolveAsync(admin.AuthUserId!.Value, client.Id, "admin@lgu.test", null)).Should().NotBeNull();
        (await f.Resolver.ResolveAsync(b, client.Id, "b@lgu.test", null)).Should().BeNull("they were revoked on their own");
    }

    /// <summary>A database whose first save loses a race: another writer got the same client in just before, and the save is refused.</summary>
    private sealed class RacingDb(DbContextOptions<PortalDbContext> options, Action competitor) : PortalDbContext(options)
    {
        private bool _raced;

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (_raced)
                return base.SaveChangesAsync(cancellationToken);
            _raced = true;
            competitor();
            throw new DbUpdateException("Duplicate entry for key 'IX_Clients_AgencyId_Code'.");
        }
    }

    [Fact]
    public async Task Two_invites_creating_the_same_new_client_at_once_end_up_with_one_client()
    {
        var options = new DbContextOptionsBuilder<PortalDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var agency = Guid.NewGuid();
        var id = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var racing = new RacingDb(options, () =>
        {
            using var other = new PortalDbContext(options);
            other.Clients.Add(new Client { Id = id, AgencyId = agency, ExternalId = id.ToString("D"), Code = "RACE", Name = "Racer", IsActive = false, CreatedAt = now, UpdatedAt = now });
            other.SaveChanges();
        });
        var tenant = new FakeTenant(new FakeIdentity());
        var directory = new ClientDirectory(
            racing, tenant, new ClientAccessCache(new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions())),
            new ActivityRecorder(racing, TimeProvider.System), TimeProvider.System);

        var client = await directory.EnsureAsync(agency, new HrisClientRef(id, "race", "Racer"), activate: true);

        client.Id.Should().Be(id);
        client.IsActive.Should().BeTrue("this invite is what switches it on");
        await using var verify = new PortalDbContext(options);
        (await verify.Clients.CountAsync()).Should().Be(1);
        tenant.UpsertCalls.Should().BeGreaterThan(0, "Tenant Service still hears about it");
    }

    [Fact]
    public async Task Someone_who_sees_only_some_sites_cannot_hand_out_the_others()
    {
        var f = new Fixture();
        var (client, _, admin) = await f.NewClientAsync();
        var s1 = await f.Agency.AddSiteAsync(f.AgencyActor, client.Id, new SiteRequest("S1", "Site 1", null));
        var s2 = await f.Agency.AddSiteAsync(f.AgencyActor, client.Id, new SiteRequest("S2", "Site 2", null));
        var delegateRole = await f.Roles.CreateAsync(admin, null, new RoleRequest("Delegate", null, [Permissions.UsersView, Permissions.UsersInvite, Permissions.UsersAssignRoles]));
        var supervisor = f.Tenant.RoleId("Site Supervisor");
        var invited = await f.Users.InviteAsync(admin, null, new InviteUserRequest("d@lgu.test", "D", [delegateRole.Id], [s1.Id], false));
        await f.Auth.AcceptInviteAsync(new AcceptInviteRequest(f.Tenant.LastToken, "Passw0rd!long"), null);
        var delegated = await f.ActorOfAsync(client, "d@lgu.test");

        var beyond = () => f.Users.InviteAsync(delegated, null, new InviteUserRequest("x@lgu.test", "X", [supervisor], [s2.Id], false));
        (await beyond.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);

        // A role the delegate holds, and a site they have: fine.
        await f.Users.InviteAsync(delegated, null, new InviteUserRequest("y@lgu.test", "Y", [delegateRole.Id], [s1.Id], false));
        (await f.Db.Users.AnyAsync(u => u.Email == "y@lgu.test")).Should().BeTrue();
        invited.Should().NotBeNull();
    }

    [Fact]
    public async Task The_agencys_own_switch_records_who_turned_the_client_off_and_tells_tenant_service_first()
    {
        var f = new Fixture();
        var (client, _, _) = await f.NewClientAsync();

        await f.Agency.SetActiveAsync(f.AgencyActor, client.Id, false);
        (await f.Db.Clients.SingleAsync()).DeactivatedBy.Should().Be(ClientDeactivation.Agency);

        f.Tenant.Outage = true;
        var act = () => f.Agency.SetActiveAsync(f.AgencyActor, client.Id, true);
        await act.Should().ThrowAsync<PortalException>();
        (await f.Db.Clients.SingleAsync()).IsActive.Should().BeFalse("a failed switch-on leaves nothing half done");
    }
}
