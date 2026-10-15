using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Core.Services;
using ClientPortal.Domain.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ClientPortal.Tests;

/// <summary>
/// The one-time move of access from the portal's old tables (users, roles, assignments, invitations) to Tenant Service: nobody loses or gains
/// a permission, what cannot move is reported, and it can be repeated and re-checked.
/// </summary>
public class MigrationTests
{
    private const string Password = "Passw0rd!long";

    /// <summary>What the portal looked like before: one client, with its people in the old tables and nothing in Tenant Service.</summary>
    private sealed record Old(
        Client Client, ClientUser Admin, ClientUser Executive, ClientUser Auditor, ClientUser NoRole, ClientUser Switchedoff, ClientUser Pending, ClientUser Lapsed);

    private static ClientRole Role(IPortalDb db, Client client, string name, bool builtIn, params string[] permissions)
    {
        var role = new ClientRole { AgencyId = client.AgencyId, ClientId = client.Id, Name = name, IsBuiltIn = builtIn, Description = name + " role" };
        foreach (var key in permissions)
            role.Permissions.Add(new ClientRolePermission { AgencyId = client.AgencyId, RoleId = role.Id, Permission = key });
        db.Roles.Add(role);
        return role;
    }

    private static async Task<Old> SeedOldAsync(IPortalDb db, FakeIdentity identity, Guid agencyId, string code = "OLD", Func<string, Guid>? account = null)
    {
        account ??= email => identity.AddAccount(email, Password);
        var client = new Client { AgencyId = agencyId, Code = code, Name = code + " Corp", IsActive = true };
        db.Clients.Add(client);
        ClientProvisioner.Seed(db, client, null, DateTime.UtcNow);
        foreach (var built in BuiltInRoles.All)
            Role(db, client, built.Name, true, built.Permissions);
        var night = Role(db, client, "Night Auditor", false, Permissions.TimeLogsView, Permissions.TimeLogsExport);

        ClientUser User(string email, Guid? login, bool admin = false, bool active = true) =>
            db.Users.Add(new ClientUser { AgencyId = agencyId, ClientId = client.Id, Email = email, FullName = email.Split('@')[0], AuthUserId = login, IsClientAdmin = admin, IsActive = active }).Entity;

        // Stored lower-case, as the portal always has.
        var domain = code.ToLowerInvariant();
        var admin = User($"admin@{domain}.test", account($"admin@{domain}.test"), admin: true);
        var exec = User($"exec@{domain}.test", account($"exec@{domain}.test"));
        var auditor = User($"auditor@{domain}.test", account($"auditor@{domain}.test"));
        var norole = User($"norole@{domain}.test", account($"norole@{domain}.test"));
        var off = User($"off@{domain}.test", account($"off@{domain}.test"), active: false);
        var pending = User($"pending@{domain}.test", null);
        var lapsed = User($"lapsed@{domain}.test", null);

        void Give(ClientUser user, ClientRole role) => db.UserRoles.Add(new ClientUserRole { AgencyId = agencyId, UserId = user.Id, RoleId = role.Id });
        var roles = db.Roles.Local.Where(r => r.ClientId == client.Id).ToDictionary(r => r.Name);
        Give(exec, roles["Client Executive"]);
        Give(auditor, night);
        Give(auditor, roles["Finance Manager"]);
        Give(off, roles["Finance Manager"]);
        Give(pending, roles["Site Supervisor"]);
        Give(lapsed, roles["Site Supervisor"]);

        db.Invites.Add(new ClientUserInvite { AgencyId = agencyId, ClientId = client.Id, UserId = pending.Id, TokenHash = "p", ExpiresAt = DateTime.UtcNow.AddDays(3) });
        db.Invites.Add(new ClientUserInvite { AgencyId = agencyId, ClientId = client.Id, UserId = lapsed.Id, TokenHash = "l", ExpiresAt = DateTime.UtcNow.AddDays(-3) });
        await db.SaveChangesAsync();
        return new Old(client, admin, exec, auditor, norole, off, pending, lapsed);
    }

    private static async Task<IReadOnlySet<string>> SignInPermissionsAsync(Fixture f, string email) =>
        (await f.Auth.LoginAsync(new LoginRequest(email, Password), null)).User.Permissions.ToHashSet();

    private static AccessMigrationService Migration(Fixture f) =>
        new(f.Db, f.Tenant, f.Tenant, f.Cache, TimeProvider.System);

    // ── The move ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_dry_run_reports_what_would_move_and_sends_nothing_anywhere()
    {
        var f = new Fixture();
        var old = await SeedOldAsync(f.Db, f.Identity, f.AgencyId);

        var report = await Migration(f).MigrateAsync(f.AgencyActor, null, dryRun: true);

        report.DryRun.Should().BeTrue();
        var client = report.Clients.Single();
        // 1 custom role; 5 people with a login, of whom 4 hold a role (the fifth holds none); 1 waiting invitation still live.
        (client.CustomRoles, client.MembersFound, client.MembersImported, client.InvitationsReissued).Should().Be((1, 5, 4, 1));
        client.Warnings.Should().ContainSingle().Which.Should().Contain("norole@");
        f.Tenant.ImportCalls.Should().Be(0);
        f.Tenant.UpsertCalls.Should().Be(0);
        f.Tenant.InvitationsSent.Should().Be(0);
        (await f.Db.Invites.CountAsync(i => i.RevokedAt != null)).Should().Be(0);
        _ = old;
    }

    [Fact]
    public async Task After_the_move_everyone_can_do_exactly_what_they_could_before()
    {
        var f = new Fixture();
        var old = await SeedOldAsync(f.Db, f.Identity, f.AgencyId);
        var enabled = Permissions.ForModules(ClientProvisioner.DefaultModules.ToHashSet()).ToHashSet();
        var executivePermissions = BuiltInRoles.All.Single(r => r.Name == "Client Executive").Permissions.Where(enabled.Contains).ToHashSet();

        var report = await Migration(f).MigrateAsync(f.AgencyActor, null, dryRun: false);

        report.Clients.Single().Mismatches.Should().BeEmpty("nobody's permissions changed");
        (await SignInPermissionsAsync(f, "admin@OLD.test")).Should().BeEquivalentTo(enabled);
        (await SignInPermissionsAsync(f, "exec@OLD.test")).Should().BeEquivalentTo(executivePermissions);
        var auditor = await SignInPermissionsAsync(f, "auditor@OLD.test");
        auditor.Should().Contain([Permissions.TimeLogsView, Permissions.TimeLogsExport, Permissions.InvoicesView, Permissions.PaymentsSubmitProof]);
        // Their rows, sites and history are untouched: the same person is the same id.
        (await f.Auth.LoginAsync(new LoginRequest("exec@OLD.test", Password), null)).User.Id.Should().Be(old.Executive.Id);
    }

    [Fact]
    public async Task People_who_cannot_come_over_are_reported_and_a_switched_off_person_stays_off()
    {
        var f = new Fixture();
        await SeedOldAsync(f.Db, f.Identity, f.AgencyId);

        var report = await Migration(f).MigrateAsync(f.AgencyActor, null, dryRun: false);

        var client = report.Clients.Single();
        client.MembersImported.Should().Be(4, "the admin, the executive, the auditor and the switched-off person, who comes over switched off");
        client.Warnings.Should().Contain(w => w.Contains("norole@old.test") && w.Contains("holds no role"));
        // The person with no role cannot sign in any more (until given one); the switched-off person still can't.
        var noRole = () => f.Auth.LoginAsync(new LoginRequest("norole@OLD.test", Password), null);
        (await noRole.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
        var off = () => f.Auth.LoginAsync(new LoginRequest("off@OLD.test", Password), null);
        (await off.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
    }

    [Fact]
    public async Task Waiting_invitations_are_sent_again_from_auth_service_and_the_old_links_retired()
    {
        var f = new Fixture();
        var old = await SeedOldAsync(f.Db, f.Identity, f.AgencyId);

        var report = await Migration(f).MigrateAsync(f.AgencyActor, null, dryRun: false);

        report.Clients.Single().InvitationsReissued.Should().Be(1, "the lapsed one is not sent again");
        f.Tenant.InvitationsSent.Should().Be(1);
        (await f.Tenant.ListPendingAsync(old.Client.Id)).Select(i => i.Email).Should().Equal("pending@old.test");
        (await f.Db.Invites.AsNoTracking().SingleAsync(i => i.UserId == old.Pending.Id)).RevokedAt.Should().NotBeNull();
        (await f.Db.Invites.AsNoTracking().SingleAsync(i => i.UserId == old.Lapsed.Id)).RevokedAt.Should().BeNull();

        // And the new link works: the person arrives and gets the row they were waiting in (with its sites).
        var accepted = await f.Auth.AcceptInviteAsync(new AcceptInviteRequest(f.Tenant.LastToken, Password), null);
        accepted.User.Id.Should().Be(old.Pending.Id);
        accepted.User.Permissions.Should().Contain(Permissions.TimeLogsSignoff);
    }

    [Fact]
    public async Task Running_it_again_is_harmless()
    {
        var f = new Fixture();
        await SeedOldAsync(f.Db, f.Identity, f.AgencyId);
        await Migration(f).MigrateAsync(f.AgencyActor, null, dryRun: false);
        var sent = f.Tenant.InvitationsSent;

        var again = await Migration(f).MigrateAsync(f.AgencyActor, null, dryRun: false);

        again.Clients.Single().Mismatches.Should().BeEmpty();
        again.Clients.Single().InvitationsReissued.Should().Be(0);
        f.Tenant.InvitationsSent.Should().Be(sent, "nobody is invited twice");
        (await SignInPermissionsAsync(f, "exec@OLD.test")).Should().Contain(Permissions.TimeLogsSignoff);
    }

    // ── Checking ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Verify_before_the_move_says_everybody_would_lose_everything()
    {
        var f = new Fixture();
        await SeedOldAsync(f.Db, f.Identity, f.AgencyId);

        var report = await Migration(f).VerifyAsync(f.AgencyActor, null);

        report.Clean.Should().BeFalse();
        report.Clients.Single().Mismatches.Select(m => m.Email).Should().BeEquivalentTo("admin@old.test", "exec@old.test", "auditor@old.test");
        report.Clients.Single().Mismatches.Should().OnlyContain(m => m.Lost.Count > 0 && m.Gained.Count == 0);
        f.Tenant.ImportCalls.Should().Be(0, "verifying changes nothing");
    }

    [Fact]
    public async Task Verify_after_the_move_spots_a_difference_that_appears_later()
    {
        var f = new Fixture();
        var old = await SeedOldAsync(f.Db, f.Identity, f.AgencyId);
        await Migration(f).MigrateAsync(f.AgencyActor, null, dryRun: false);
        (await Migration(f).VerifyAsync(f.AgencyActor, null)).Clients.Single().Mismatches.Should().BeEmpty();

        f.Tenant.SetActiveDirect(old.Executive.AuthUserId!.Value, old.Client.Id, false);

        var mismatch = (await Migration(f).VerifyAsync(f.AgencyActor, null)).Clients.Single().Mismatches.Should().ContainSingle().Subject;
        mismatch.Email.Should().Be("exec@old.test");
        mismatch.Lost.Should().Contain(Permissions.TimeLogsSignoff);
    }

    [Fact]
    public async Task Permissions_in_switched_off_sections_do_not_count_as_a_difference()
    {
        var f = new Fixture();
        var old = await SeedOldAsync(f.Db, f.Identity, f.AgencyId);
        // Reports is on by default; the vault is not, yet a custom role carried it.
        Role(f.Db, old.Client, "Vaulty", false, Permissions.VaultView, Permissions.TimeLogsView);
        await f.Db.SaveChangesAsync();
        f.Db.UserRoles.Add(new ClientUserRole { AgencyId = f.AgencyId, UserId = old.Executive.Id, RoleId = (await f.Db.Roles.FirstAsync(r => r.Name == "Vaulty")).Id });
        await f.Db.SaveChangesAsync();

        var report = await Migration(f).MigrateAsync(f.AgencyActor, null, dryRun: false);

        report.Clients.Single().Mismatches.Should().BeEmpty();
    }

    [Fact]
    public async Task A_permission_the_portal_no_longer_knows_is_left_out_with_a_warning()
    {
        var f = new Fixture();
        var old = await SeedOldAsync(f.Db, f.Identity, f.AgencyId);
        Role(f.Db, old.Client, "Legacy", false, Permissions.TimeLogsView, "retired:thing");
        await f.Db.SaveChangesAsync();

        var report = await Migration(f).MigrateAsync(f.AgencyActor, null, dryRun: false);

        report.Clients.Single().Warnings.Should().Contain(w => w.Contains("Legacy") && w.Contains("retired:thing"));
    }

    // ── Who may, and where ───────────────────────────────────────────────────

    [Fact]
    public async Task Only_agency_staff_run_it_and_only_over_their_own_agencys_clients()
    {
        var f = new Fixture();
        var old = await SeedOldAsync(f.Db, f.Identity, f.AgencyId);
        var other = await SeedOldAsync(f.Db, f.Identity, Guid.NewGuid(), "ELSE");
        var clientUser = new Actor(f.AgencyId, old.Client.Id, old.Admin.Id, "Admin", false, true, new HashSet<string>(), null, old.Admin.AuthUserId);

        var denied = () => Migration(f).MigrateAsync(clientUser, null, dryRun: true);
        (await denied.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);

        var report = await Migration(f).MigrateAsync(f.AgencyActor, null, dryRun: true);
        report.Clients.Select(c => c.ClientId).Should().Equal(old.Client.Id);
        var notTheirs = () => Migration(f).MigrateAsync(f.AgencyActor, other.Client.Id, dryRun: true);
        (await notTheirs.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(404);
    }

    [Fact]
    public async Task One_client_can_be_moved_on_its_own()
    {
        var f = new Fixture();
        var first = await SeedOldAsync(f.Db, f.Identity, f.AgencyId, "AAA");
        await SeedOldAsync(f.Db, f.Identity, f.AgencyId, "BBB");

        await Migration(f).MigrateAsync(f.AgencyActor, first.Client.Id, dryRun: false);

        f.Tenant.ImportCalls.Should().Be(1);
        (await f.Auth.LoginAsync(new LoginRequest("exec@AAA.test", Password), null)).User.Permissions.Should().NotBeEmpty();
        var notYet = () => f.Auth.LoginAsync(new LoginRequest("exec@BBB.test", Password), null);
        (await notYet.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
    }

    [Fact]
    public async Task If_tenant_service_is_down_the_move_stops_with_a_503_and_changes_nothing_here()
    {
        var f = new Fixture();
        var old = await SeedOldAsync(f.Db, f.Identity, f.AgencyId);
        f.Tenant.Outage = true;

        var act = () => Migration(f).MigrateAsync(f.AgencyActor, null, dryRun: false);

        (await act.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(503);
        (await f.Db.Invites.CountAsync(i => i.RevokedAt != null)).Should().Be(0);
        _ = old;
    }
}

/// <summary>The same move over HTTP: agency staff only, and a dry run unless asked otherwise.</summary>
public class MigrationEndpointTests : IClassFixture<PortalFactory>
{
    private readonly PortalFactory _factory;
    private readonly HttpClient _http;

    public MigrationEndpointTests(PortalFactory factory)
    {
        _factory = factory;
        _http = factory.CreateClient();
    }

    private HttpRequestMessage Post(string url, string bearer)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return request;
    }

    [Fact]
    public async Task It_is_a_dry_run_unless_asked_otherwise_and_clients_cannot_use_it()
    {
        await _factory.WithScopeAsync(async sp =>
        {
            await SeedOldPublicAsync(sp.GetRequiredService<IPortalDb>());
            return 0;
        });

        var dry = await _http.SendAsync(Post("/api/v1/migration/access", _factory.AgencyToken()));
        dry.StatusCode.Should().Be(HttpStatusCode.OK);
        (await dry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("dryRun").GetBoolean().Should().BeTrue();
        _factory.Tenant.ImportCalls.Should().Be(0);

        var real = await _http.SendAsync(Post("/api/v1/migration/access?dryRun=false", _factory.AgencyToken()));
        real.StatusCode.Should().Be(HttpStatusCode.OK);
        _factory.Tenant.ImportCalls.Should().Be(1);

        var verify = await _http.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/api/v1/migration/access/verify")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", _factory.AgencyToken()) },
        });
        verify.StatusCode.Should().Be(HttpStatusCode.OK);
        (await verify.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("clean").GetBoolean().Should().BeTrue();

        // A client's own token, and a staff member without the right permission, are turned away.
        (await _http.SendAsync(Post("/api/v1/migration/access?dryRun=false", _factory.AgencyToken(role: "Member")))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var (_, clientAccess, _) = await _factory.SignedInClientAdminAsync(_http, "MIG");
        (await _http.SendAsync(Post("/api/v1/migration/access?dryRun=false", clientAccess))).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized);
    }

    private async Task SeedOldPublicAsync(IPortalDb db)
    {
        var client = new Client { AgencyId = _factory.AgencyId, Code = "HTTP", Name = "Http Corp", IsActive = true };
        db.Clients.Add(client);
        ClientProvisioner.Seed(db, client, null, DateTime.UtcNow);
        var role = new ClientRole { AgencyId = _factory.AgencyId, ClientId = client.Id, Name = "Client Executive", IsBuiltIn = true };
        foreach (var key in BuiltInRoles.All.Single(r => r.Name == role.Name).Permissions)
            role.Permissions.Add(new ClientRolePermission { AgencyId = _factory.AgencyId, RoleId = role.Id, Permission = key });
        db.Roles.Add(role);
        var account = _factory.Identity.AddAccount("old@http.test", "Passw0rd!long");
        var user = db.Users.Add(new ClientUser { AgencyId = _factory.AgencyId, ClientId = client.Id, Email = "old@http.test", FullName = "Old", AuthUserId = account }).Entity;
        db.UserRoles.Add(new ClientUserRole { AgencyId = _factory.AgencyId, UserId = user.Id, RoleId = role.Id });
        await db.SaveChangesAsync();
    }
}
