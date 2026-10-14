using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Core.Services;
using ClientPortal.Domain.Entities;
using ClientPortal.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClientPortal.Tests;

public class CapturingEmail : IEmailSender
{
    public List<(string To, string Body)> Sent { get; } = [];

    public Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default)
    {
        Sent.Add((to, htmlBody));
        return Task.CompletedTask;
    }

    public string LastToken() => System.Text.RegularExpressions.Regex.Match(Sent[^1].Body, "token=([0-9a-f]+)").Groups[1].Value;
}

public class Fixture
{
    public PortalDbContext Db { get; }
    public CapturingEmail Email { get; } = new();
    public FakeIdentity Identity { get; } = new();
    public ClientUserService Users { get; }
    public ClientRoleService Roles { get; }
    public AgencyClientService Agency { get; }
    public ClientAuthService Auth { get; }
    public Guid AgencyId { get; } = Guid.NewGuid();
    public Actor AgencyActor { get; }

    /// <summary>
    /// An in-memory database, unless PORTAL_TEST_MYSQL is set to a MySQL connection string without a database name (for example
    /// "Server=localhost;Port=33907;User=root;Password=...;"). Then every test gets its own schema on that server, which runs the whole
    /// suite against the real provider: column types, unique indexes, case rules and transactions behave as in production.
    /// </summary>
    private static PortalDbContext NewDatabase()
    {
        var server = Environment.GetEnvironmentVariable("PORTAL_TEST_MYSQL");
        if (string.IsNullOrWhiteSpace(server))
            return new PortalDbContext(new DbContextOptionsBuilder<PortalDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var connection = $"{server.TrimEnd(';')};Database=pt_{Guid.NewGuid():N};";
        var db = new PortalDbContext(new DbContextOptionsBuilder<PortalDbContext>().UseMySql(connection, new MySqlServerVersion(new Version(8, 4, 8))).Options);
        db.Database.EnsureCreated();
        return db;
    }

    public Fixture()
    {
        Db = NewDatabase();
        var clock = TimeProvider.System;
        var opts = Options.Create(new PortalSettings());
        var resolver = new PermissionResolver(Db);
        var activity = new ActivityRecorder(Db, clock);
        var issuer = new InviteIssuer(Db, Email, opts, clock);
        Users = new ClientUserService(Db, resolver, issuer, Identity, activity, clock);
        Roles = new ClientRoleService(Db, resolver, activity, clock);
        Agency = new AgencyClientService(Db, issuer, activity, clock);
        Auth = new ClientAuthService(Db, Identity, resolver, issuer, activity, opts, clock);
        AgencyActor = new Actor(AgencyId, null, Guid.NewGuid(), "agency", true, false, new HashSet<string>());
    }

    public async Task<(Client Client, ClientUser Admin, Actor AdminActor)> NewClientAsync(string code = "LGU")
    {
        var dto = await Agency.CreateAsync(AgencyActor, new CreateClientRequest(code, code + " Corp", null, $"admin@{code}.test", "Admin", null));
        var admin = await Db.Users.FirstAsync(u => u.ClientId == dto.Id);
        var accepted = await Auth.AcceptInviteAsync(new AcceptInviteRequest(Email.LastToken(), "Passw0rd!long"), null);
        accepted.User.IsClientAdmin.Should().BeTrue();
        var actor = new Actor(AgencyId, dto.Id, admin.Id, "Admin", false, true, new HashSet<string>());
        return (await Db.Clients.FirstAsync(c => c.Id == dto.Id), admin, actor);
    }

    public Actor Member(Client client, ClientUser user, params string[] perms) =>
        new(AgencyId, client.Id, user.Id, user.FullName, false, false, perms.ToHashSet());
}

public class ClientUserAdministrationTests
{
    [Fact]
    public async Task Client_admin_invites_user_with_roles_and_user_accepts()
    {
        var f = new Fixture();
        var (client, _, admin) = await f.NewClientAsync();
        var finance = await f.Db.Roles.FirstAsync(r => r.ClientId == client.Id && r.Name == "Finance Manager");

        var dto = await f.Users.InviteAsync(admin, null, new InviteUserRequest("Ann@lgu.test", "Ann", [finance.Id], null, false));
        dto.InvitePending.Should().BeTrue();
        dto.RoleIds.Should().Equal(finance.Id);

        var login = await f.Auth.AcceptInviteAsync(new AcceptInviteRequest(f.Email.LastToken(), "Passw0rd!long"), null);
        login.User.Permissions.Should().Contain(Permissions.InvoicesView).And.NotContain(Permissions.UsersInvite);
    }

    [Fact]
    public async Task Invite_token_is_single_use()
    {
        var f = new Fixture();
        var (_, _, admin) = await f.NewClientAsync();
        await f.Users.InviteAsync(admin, null, new InviteUserRequest("b@lgu.test", "B", null, null, false));
        var token = f.Email.LastToken();
        await f.Auth.AcceptInviteAsync(new AcceptInviteRequest(token, "Passw0rd!long"), null);
        var again = () => f.Auth.AcceptInviteAsync(new AcceptInviteRequest(token, "Passw0rd!long2"), null);
        await again.Should().ThrowAsync<PortalException>();
    }

    [Fact]
    public async Task User_without_assign_permission_cannot_assign_roles_and_cannot_escalate()
    {
        var f = new Fixture();
        var (client, _, admin) = await f.NewClientAsync();
        var finance = await f.Db.Roles.FirstAsync(r => r.ClientId == client.Id && r.Name == "Finance Manager");
        var invoiceOnly = await f.Roles.CreateAsync(admin, null, new RoleRequest("Invoices", null, [Permissions.InvoicesView]));
        var target = await f.Users.InviteAsync(admin, null, new InviteUserRequest("t@lgu.test", "T", null, null, false));

        var mgrUser = await f.Db.Users.FirstAsync(u => u.Email == "t@lgu.test");
        var noPerm = f.Member(client, mgrUser, Permissions.UsersView);
        var denied = () => f.Users.AssignRolesAsync(noPerm, target.Id, new AssignRolesRequest([invoiceOnly.Id]));
        (await denied.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);

        // Holds assign-roles + invoices:view only: can hand out the invoices role, not Finance Manager (has payments:submitproof etc.).
        var delegateActor = f.Member(client, mgrUser, Permissions.UsersAssignRoles, Permissions.InvoicesView);
        var other = await f.Users.InviteAsync(admin, null, new InviteUserRequest("o@lgu.test", "O", null, null, false));
        await f.Users.AssignRolesAsync(delegateActor, other.Id, new AssignRolesRequest([invoiceOnly.Id]));
        var escalate = () => f.Users.AssignRolesAsync(delegateActor, other.Id, new AssignRolesRequest([finance.Id]));
        (await escalate.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
    }

    [Fact]
    public async Task User_cannot_change_own_roles()
    {
        var f = new Fixture();
        var (client, _, admin) = await f.NewClientAsync();
        var u = await f.Users.InviteAsync(admin, null, new InviteUserRequest("s@lgu.test", "S", null, null, false));
        var self = f.Member(client, await f.Db.Users.FirstAsync(x => x.Id == u.Id), Permissions.UsersAssignRoles);
        var act = () => f.Users.AssignRolesAsync(self, u.Id, new AssignRolesRequest([]));
        (await act.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
    }

    [Fact]
    public async Task Last_client_admin_cannot_be_demoted_or_deactivated()
    {
        var f = new Fixture();
        var (_, adminUser, admin) = await f.NewClientAsync();
        var demote = () => f.Users.SetClientAdminAsync(f.AgencyActor, adminUser.Id, false);
        (await demote.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(409);
        var deactivate = () => f.Users.SetActiveAsync(f.AgencyActor, adminUser.Id, false);
        (await deactivate.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(409);
        _ = admin;
    }

    [Fact]
    public async Task Admin_of_one_client_cannot_see_or_touch_another_clients_users()
    {
        var f = new Fixture();
        var (_, _, adminA) = await f.NewClientAsync("AAA");
        var (_, userB, adminB) = await f.NewClientAsync("BBB");
        var list = await f.Users.ListAsync(adminA, null);
        list.Should().NotContain(u => u.Id == userB.Id);
        var act = () => f.Users.SetActiveAsync(adminA, userB.Id, false);
        (await act.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(404);
        var cross = () => f.Users.ListAsync(adminA, adminB.ClientId);
        (await cross.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
    }

    [Fact]
    public async Task Role_cannot_include_permission_of_switched_off_module_and_effective_permissions_follow_switches()
    {
        var f = new Fixture();
        var (client, _, admin) = await f.NewClientAsync();
        var act = () => f.Roles.CreateAsync(admin, null, new RoleRequest("Vault", null, [Permissions.VaultView]));
        await act.Should().ThrowAsync<PortalException>();

        await f.Agency.SetModulesAsync(f.AgencyActor, client.Id, new SetModulesRequest(new Dictionary<PortalModule, bool> { [PortalModule.Invoicing] = false }));
        var login = await f.Auth.LoginAsync(new LoginRequest("admin@LGU.test", "Passw0rd!long"), null);
        login.User.Permissions.Should().NotContain(Permissions.InvoicesView).And.Contain(Permissions.TimeLogsView);
    }

    [Fact]
    public async Task Site_assignments_restrict_what_non_admin_users_see()
    {
        var f = new Fixture();
        var (client, _, admin) = await f.NewClientAsync();
        var s1 = await f.Agency.AddSiteAsync(f.AgencyActor, client.Id, new SiteRequest("S1", "Site 1", null));
        await f.Agency.AddSiteAsync(f.AgencyActor, client.Id, new SiteRequest("S2", "Site 2", null));
        var u = await f.Users.InviteAsync(admin, null, new InviteUserRequest("v@lgu.test", "V", null, [s1.Id], false));
        var member = f.Member(client, await f.Db.Users.FirstAsync(x => x.Id == u.Id));

        (await f.Agency.ListSitesAsync(member, null)).Select(s => s.Code).Should().Equal("S1");
        (await f.Agency.ListSitesAsync(admin, null)).Should().HaveCount(2);
    }

    [Fact]
    public async Task Role_change_applies_to_the_very_next_refresh_without_signing_in_again()
    {
        var f = new Fixture();
        var (client, _, admin) = await f.NewClientAsync();
        var exec = await f.Db.Roles.FirstAsync(r => r.ClientId == client.Id && r.Name == "Client Executive");
        var u = await f.Users.InviteAsync(admin, null, new InviteUserRequest("w@lgu.test", "W", null, null, false));
        var session = await f.Auth.AcceptInviteAsync(new AcceptInviteRequest(f.Email.LastToken(), "Passw0rd!long"), null);
        session.User.Permissions.Should().BeEmpty();

        await f.Users.AssignRolesAsync(admin, u.Id, new AssignRolesRequest([exec.Id]));

        var refreshed = await f.Auth.RefreshAsync(new RefreshRequest(session.RefreshToken));
        refreshed.User.Permissions.Should().Contain(Permissions.TimeLogsSignoff);
        refreshed.RefreshToken.Should().NotBe(session.RefreshToken);
    }

    [Fact]
    public async Task Custom_role_can_be_edited_and_deleted_only_when_unused()
    {
        var f = new Fixture();
        var (client, _, admin) = await f.NewClientAsync();
        var role = await f.Roles.CreateAsync(admin, null, new RoleRequest("Viewer", null, [Permissions.InvoicesView]));
        var updated = await f.Roles.UpdateAsync(admin, role.Id, new RoleRequest("Viewer+", "more", [Permissions.InvoicesView, Permissions.PaymentsView]));
        updated.Permissions.Should().BeEquivalentTo([Permissions.InvoicesView, Permissions.PaymentsView]);
        (await f.Db.RolePermissions.CountAsync(p => p.RoleId == role.Id)).Should().Be(2);

        var user = await f.Users.InviteAsync(admin, null, new InviteUserRequest("r@lgu.test", "R", [role.Id], null, false));
        var inUse = () => f.Roles.DeleteAsync(admin, role.Id);
        (await inUse.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(409);

        await f.Users.AssignRolesAsync(admin, user.Id, new AssignRolesRequest([]));
        await f.Roles.DeleteAsync(admin, role.Id);
        (await f.Db.Roles.AnyAsync(r => r.Id == role.Id)).Should().BeFalse();
        _ = client;
    }

}

/// <summary>Sign-in goes through the identity service; the portal decides who is one of its users and what they may do.</summary>
public class ClientSignInTests
{
    private const string Password = "Passw0rd!long";

    [Fact]
    public async Task Accepting_an_invitation_creates_the_login_and_signs_the_person_in()
    {
        var f = new Fixture();
        var (_, adminUser, _) = await f.NewClientAsync();

        adminUser = await f.Db.Users.AsNoTracking().FirstAsync(u => u.Id == adminUser.Id);
        adminUser.AuthUserId.Should().Be(f.Identity.AccountOf("admin@LGU.test"));
        f.Identity.AccountOf("admin@LGU.test").Should().NotBeNull();
        (await f.Db.Invites.AllAsync(i => i.AcceptedAt != null)).Should().BeTrue();
    }

    [Fact]
    public async Task A_wrong_password_is_refused_by_the_identity_service_and_nothing_is_linked()
    {
        var f = new Fixture();
        await f.NewClientAsync();

        var act = () => f.Auth.LoginAsync(new LoginRequest("admin@LGU.test", "nope-nope-nope"), null);

        (await act.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(401);
    }

    [Fact]
    public async Task Someone_with_a_login_but_no_place_in_the_portal_is_turned_away_and_holds_no_session()
    {
        var f = new Fixture();
        f.Identity.AddAccount("stranger@hris.test", Password);

        var act = () => f.Auth.LoginAsync(new LoginRequest("stranger@hris.test", Password), null);

        (await act.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
        f.Identity.LiveSessions.Should().Be(0);
    }

    [Fact]
    public async Task An_invited_person_who_already_has_a_login_uses_it_and_is_linked_on_first_sign_in()
    {
        var f = new Fixture();
        var (_, _, admin) = await f.NewClientAsync();
        var existing = f.Identity.AddAccount("both@lgu.test", "Their0wn!password");
        var invited = await f.Users.InviteAsync(admin, null, new InviteUserRequest("both@lgu.test", "Both", null, null, false));
        invited.InvitePending.Should().BeTrue();

        // The invitation link cannot create a second login for the same email, and says what to do instead.
        var accept = () => f.Auth.AcceptInviteAsync(new AcceptInviteRequest(f.Email.LastToken(), Password), null);
        var refused = (await accept.Should().ThrowAsync<PortalException>()).Which;
        refused.Status.Should().Be(409);
        refused.Message.Should().Contain("Sign in");
        (await f.Db.Users.AsNoTracking().FirstAsync(u => u.Id == invited.Id)).AuthUserId.Should().BeNull();

        var login = await f.Auth.LoginAsync(new LoginRequest("both@lgu.test", "Their0wn!password"), null);

        login.User.Id.Should().Be(invited.Id);
        (await f.Db.Users.AsNoTracking().FirstAsync(u => u.Id == invited.Id)).AuthUserId.Should().Be(existing);
        (await f.Db.Invites.Where(i => i.UserId == invited.Id).AllAsync(i => i.AcceptedAt != null)).Should().BeTrue();
    }

    [Fact]
    public async Task A_deactivated_user_cannot_sign_in_or_refresh()
    {
        var f = new Fixture();
        var (client, _, admin) = await f.NewClientAsync();
        var u = await f.Users.InviteAsync(admin, null, new InviteUserRequest("x@lgu.test", "X", null, null, false));
        var session = await f.Auth.AcceptInviteAsync(new AcceptInviteRequest(f.Email.LastToken(), Password), null);

        await f.Users.SetActiveAsync(admin, u.Id, false);

        var login = () => f.Auth.LoginAsync(new LoginRequest("x@lgu.test", Password), null);
        (await login.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
        var refresh = () => f.Auth.RefreshAsync(new RefreshRequest(session.RefreshToken));
        (await refresh.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(401);
        _ = client;
    }

    [Fact]
    public async Task Users_of_a_deactivated_client_cannot_sign_in()
    {
        var f = new Fixture();
        var (client, _, _) = await f.NewClientAsync();

        await f.Agency.SetActiveAsync(f.AgencyActor, client.Id, false);

        var act = () => f.Auth.LoginAsync(new LoginRequest("admin@LGU.test", Password), null);
        (await act.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
    }

    [Fact]
    public async Task Refresh_rotates_the_session_and_cannot_be_replayed()
    {
        var f = new Fixture();
        var (_, _, _) = await f.NewClientAsync();
        var login = await f.Auth.LoginAsync(new LoginRequest("admin@LGU.test", Password), null);

        var next = await f.Auth.RefreshAsync(new RefreshRequest(login.RefreshToken));

        next.RefreshToken.Should().NotBe(login.RefreshToken);
        next.User.Id.Should().Be(login.User.Id);
        var replay = () => f.Auth.RefreshAsync(new RefreshRequest(login.RefreshToken));
        (await replay.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(401);
    }

    [Fact]
    public async Task A_session_cannot_be_refreshed_by_somebody_the_portal_does_not_know()
    {
        var f = new Fixture();
        f.Identity.AddAccount("stranger@hris.test", Password);
        var session = await f.Identity.LoginAsync("stranger@hris.test", Password);

        var act = () => f.Auth.RefreshAsync(new RefreshRequest(session.RefreshToken));

        (await act.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(401);
        f.Identity.IsLive(session.RefreshToken).Should().BeFalse();
    }

    [Fact]
    public async Task Logout_ends_the_identity_session()
    {
        var f = new Fixture();
        await f.NewClientAsync();
        var login = await f.Auth.LoginAsync(new LoginRequest("admin@LGU.test", Password), null);

        await f.Auth.LogoutAsync(new RefreshRequest(login.RefreshToken));
        await f.Auth.LogoutAsync(new RefreshRequest(""));

        f.Identity.IsLive(login.RefreshToken).Should().BeFalse();
    }

    [Fact]
    public async Task Forgot_password_sends_a_new_invitation_to_someone_who_never_accepted_and_a_reset_to_everyone_else()
    {
        var f = new Fixture();
        var (_, _, admin) = await f.NewClientAsync();
        await f.Users.InviteAsync(admin, null, new InviteUserRequest("pending@lgu.test", "P", null, null, false));
        var sentBefore = f.Email.Sent.Count;

        await f.Auth.ForgotPasswordAsync(new ForgotPasswordRequest("pending@lgu.test"));
        f.Email.Sent.Count.Should().Be(sentBefore + 1);
        f.Identity.ResetRequested.Should().BeEmpty();

        await f.Auth.ForgotPasswordAsync(new ForgotPasswordRequest("Admin@lgu.test"));
        f.Identity.ResetRequested.Should().Equal("admin@lgu.test");
        f.Email.Sent.Count.Should().Be(sentBefore + 1);

        await f.Auth.ForgotPasswordAsync(new ForgotPasswordRequest("nobody@lgu.test"));
        f.Email.Sent.Count.Should().Be(sentBefore + 1);
        f.Identity.ResetRequested.Should().HaveCount(1);
    }

    [Fact]
    public async Task Forgot_password_does_nothing_for_a_deactivated_user()
    {
        var f = new Fixture();
        var (_, _, admin) = await f.NewClientAsync();
        var u = await f.Users.InviteAsync(admin, null, new InviteUserRequest("off@lgu.test", "Off", null, null, false));
        await f.Auth.AcceptInviteAsync(new AcceptInviteRequest(f.Email.LastToken(), Password), null);
        await f.Users.SetActiveAsync(admin, u.Id, false);

        await f.Auth.ForgotPasswordAsync(new ForgotPasswordRequest("off@lgu.test"));

        f.Identity.ResetRequested.Should().BeEmpty();
    }

    [Fact]
    public async Task Reset_password_goes_to_the_identity_service_and_ends_its_sessions()
    {
        var f = new Fixture();
        await f.NewClientAsync();
        var login = await f.Auth.LoginAsync(new LoginRequest("admin@LGU.test", Password), null);

        await f.Auth.ResetPasswordAsync(new ResetPasswordRequest("Admin@LGU.test", FakeIdentity.GoodResetToken, "N3w!Passw0rd-long"));

        f.Identity.Resets.Should().ContainSingle().Which.Should().Be(("admin@lgu.test", FakeIdentity.GoodResetToken, "N3w!Passw0rd-long"));
        f.Identity.IsLive(login.RefreshToken).Should().BeFalse();
        (await f.Auth.LoginAsync(new LoginRequest("admin@LGU.test", "N3w!Passw0rd-long"), null)).User.IsClientAdmin.Should().BeTrue();
    }

    [Theory]
    [InlineData("short1")]
    [InlineData("onlyletterspassword")]
    [InlineData("1234567890123")]
    public async Task Reset_password_refuses_a_weak_password_before_asking_the_identity_service(string weak)
    {
        var f = new Fixture();

        var act = () => f.Auth.ResetPasswordAsync(new ResetPasswordRequest("a@lgu.test", FakeIdentity.GoodResetToken, weak));

        (await act.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(400);
        f.Identity.Resets.Should().BeEmpty();
    }

    [Fact]
    public async Task A_bad_reset_link_is_reported_as_the_identity_service_says()
    {
        var f = new Fixture();
        await f.NewClientAsync();

        var act = () => f.Auth.ResetPasswordAsync(new ResetPasswordRequest("admin@LGU.test", "stale", "N3w!Passw0rd-long"));

        (await act.Should().ThrowAsync<PortalException>()).Which.Message.Should().Contain("invalid or has expired");
    }

    [Fact]
    public async Task Admins_resetting_somebodys_access_sends_the_right_kind_of_email()
    {
        var f = new Fixture();
        var (_, _, admin) = await f.NewClientAsync();
        var pending = await f.Users.InviteAsync(admin, null, new InviteUserRequest("p@lgu.test", "P", null, null, false));
        var sentBefore = f.Email.Sent.Count;

        await f.Users.ResetAccessAsync(admin, pending.Id);
        f.Email.Sent.Count.Should().Be(sentBefore + 1);
        f.Identity.ResetRequested.Should().BeEmpty();

        var active = await f.Users.InviteAsync(admin, null, new InviteUserRequest("a@lgu.test", "A", null, null, false));
        await f.Auth.AcceptInviteAsync(new AcceptInviteRequest(f.Email.LastToken(), Password), null);
        await f.Users.ResetAccessAsync(admin, active.Id);
        f.Identity.ResetRequested.Should().Equal("a@lgu.test");
    }
}
