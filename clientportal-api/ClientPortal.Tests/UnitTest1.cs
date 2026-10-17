using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Core.Services;
using ClientPortal.Domain.Entities;
using ClientPortal.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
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

    /// <summary>Stands in for Tenant Service (who belongs to each client, their roles) and for Auth Service's invitations.</summary>
    public FakeTenant Tenant { get; }
    public ClientAccessCache Cache { get; } = new(new MemoryCache(new MemoryCacheOptions()));
    public ClientAccessResolver Resolver { get; }
    public ClientUserService Users { get; }
    public ClientDirectory Directory { get; }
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
        Tenant = new FakeTenant(Identity);
        var clock = TimeProvider.System;
        var opts = Options.Create(new PortalSettings());
        var resolver = new PermissionResolver(Db);
        var activity = new ActivityRecorder(Db, clock);
        Resolver = new ClientAccessResolver(Db, Tenant, Cache, clock);
        Directory = new ClientDirectory(Db, Tenant, Cache, activity, clock);
        Users = new ClientUserService(Db, Tenant, Tenant, Identity, Cache, activity, clock, Directory);
        Roles = new ClientRoleService(Db, resolver, Tenant, Cache, activity);
        Agency = new AgencyClientService(Db, Tenant, Cache, activity, clock);
        Auth = new ClientAuthService(Db, Identity, Tenant, Resolver, activity, opts, clock);
        var agencyAccount = Guid.NewGuid();
        Tenant.AgencyAccounts.Add(agencyAccount);
        AgencyActor = new Actor(AgencyId, null, agencyAccount, "agency", true, false, new HashSet<string>(), null, agencyAccount);
    }

    public async Task<(Client Client, ClientUser Admin, Actor AdminActor)> NewClientAsync(string code = "LGU")
    {
        // As in production: HRIS has the client, and inviting its first admin makes the portal's copy under the same id.
        var hrisClient = new HrisClientRef(Guid.NewGuid(), code, code + " Corp");
        await Users.InviteAsync(AgencyActor, null, new InviteUserRequest($"admin@{code}.test", "Admin", null, null, true, hrisClient));
        var dto = new { Id = hrisClient.Id };
        var accepted = await Auth.AcceptInviteAsync(new AcceptInviteRequest(Tenant.LastToken, "Passw0rd!long"), null);
        accepted.User.IsClientAdmin.Should().BeTrue();
        var admin = await Db.Users.FirstAsync(u => u.ClientId == dto.Id);
        var actor = new Actor(AgencyId, dto.Id, admin.Id, "Admin", false, true, Permissions.All.Select(p => p.Key).ToHashSet(), null, admin.AuthUserId);
        return (await Db.Clients.FirstAsync(c => c.Id == dto.Id), admin, actor);
    }

    /// <summary>A client user the way the portal sees them on a request: what Tenant Service says they hold, narrowed to the client's switched-on sections.</summary>
    public async Task<Actor> ActorOfAsync(Client client, string email)
    {
        var account = Identity.AccountOf(email)!.Value;
        var resolved = (await Resolver.ResolveAsync(account, client.Id, email, null))!;
        return new Actor(AgencyId, client.Id, resolved.User.Id, resolved.User.FullName, false, resolved.IsClientAdmin, resolved.Permissions, null, account);
    }

    /// <summary>Invites somebody and accepts for them, so they are a member holding these roles. Returns the portal's id for them.</summary>
    public async Task<UserDto> InviteAndAcceptAsync(Actor inviter, string email, params Guid[] roleIds)
    {
        var dto = await Users.InviteAsync(inviter, null, new InviteUserRequest(email, email.Split('@')[0], roleIds, null, false));
        await Auth.AcceptInviteAsync(new AcceptInviteRequest(Tenant.LastToken, "Passw0rd!long"), null);
        return dto;
    }

    public async Task<Guid> RoleIdAsync(Actor actor, string name) => (await Roles.ListAsync(actor, null)).First(r => r.Name == name).Id;

    public Actor Member(Client client, ClientUser user, params string[] perms) =>
        new(AgencyId, client.Id, user.Id, user.FullName, false, false, perms.ToHashSet(), null, user.AuthUserId);
}

public class ClientUserAdministrationTests
{
    [Fact]
    public async Task Client_admin_invites_user_with_roles_and_user_accepts()
    {
        var f = new Fixture();
        var (_, _, admin) = await f.NewClientAsync();
        var finance = await f.RoleIdAsync(admin, "Finance Manager");

        var dto = await f.Users.InviteAsync(admin, null, new InviteUserRequest("Ann@lgu.test", "Ann", [finance], null, false));
        dto.InvitePending.Should().BeTrue();
        dto.RoleIds.Should().Equal(finance);

        var login = await f.Auth.AcceptInviteAsync(new AcceptInviteRequest(f.Tenant.LastToken, "Passw0rd!long"), null);
        login.User.Permissions.Should().Contain(Permissions.InvoicesView).And.NotContain(Permissions.UsersInvite);
        login.User.Id.Should().Be(dto.Id, "the row the invitation left waiting is the person's row once they arrive");
    }

    [Fact]
    public async Task Invite_token_is_single_use()
    {
        var f = new Fixture();
        var (_, _, admin) = await f.NewClientAsync();
        await f.Users.InviteAsync(admin, null, new InviteUserRequest("b@lgu.test", "B", [f.Tenant.RoleId("Client Executive")], null, false));
        var token = f.Tenant.LastToken;
        await f.Auth.AcceptInviteAsync(new AcceptInviteRequest(token, "Passw0rd!long"), null);
        var again = () => f.Auth.AcceptInviteAsync(new AcceptInviteRequest(token, "Passw0rd!long2"), null);
        await again.Should().ThrowAsync<PortalException>();
    }

    [Fact]
    public async Task An_invitation_needs_at_least_one_role_and_a_refused_one_leaves_nothing_behind()
    {
        var f = new Fixture();
        var (client, _, admin) = await f.NewClientAsync();

        var none = () => f.Users.InviteAsync(admin, null, new InviteUserRequest("n@lgu.test", "N", null, null, false));
        (await none.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(400);

        // Tenant Service refuses a role the inviter could not grant themselves; no row is left in the portal either.
        var delegateRole = await f.Roles.CreateAsync(admin, null, new RoleRequest("Inviter", null, [Permissions.UsersView, Permissions.UsersInvite, Permissions.UsersAssignRoles]));
        await f.InviteAndAcceptAsync(admin, "inviter@lgu.test", delegateRole.Id);
        var inviter = await f.ActorOfAsync(client, "inviter@lgu.test");
        var tooMuch = () => f.Users.InviteAsync(inviter, null, new InviteUserRequest("greedy@lgu.test", "G", [f.Tenant.RoleId("Finance Manager")], null, false));
        (await tooMuch.Should().ThrowAsync<PortalException>()).Which.Message.Should().Contain("can't grant");
        (await f.Db.Users.AnyAsync(u => u.Email == "greedy@lgu.test")).Should().BeFalse();
    }

    [Fact]
    public async Task User_without_assign_permission_cannot_assign_roles_and_cannot_escalate()
    {
        var f = new Fixture();
        var (client, _, admin) = await f.NewClientAsync();
        var invoiceOnly = await f.Roles.CreateAsync(admin, null, new RoleRequest("Invoices", null, [Permissions.InvoicesView]));
        var delegateRole = await f.Roles.CreateAsync(admin, null, new RoleRequest("Delegate", null, [Permissions.UsersView, Permissions.UsersAssignRoles, Permissions.InvoicesView]));
        var finance = await f.RoleIdAsync(admin, "Finance Manager");
        var target = await f.InviteAndAcceptAsync(admin, "t@lgu.test", invoiceOnly.Id);
        await f.InviteAndAcceptAsync(admin, "d@lgu.test", delegateRole.Id);

        // Holds users:view only: the portal itself closes it.
        var noPerm = f.Member(client, await f.Db.Users.FirstAsync(u => u.Email == "t@lgu.test"), Permissions.UsersView);
        var denied = () => f.Users.AssignRolesAsync(noPerm, target.Id, new AssignRolesRequest([invoiceOnly.Id]));
        (await denied.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);

        // Holds assign-roles + invoices:view only: can hand out the invoices role, not Finance Manager (has payments:submitproof etc.).
        var delegateActor = await f.ActorOfAsync(client, "d@lgu.test");
        var other = await f.InviteAndAcceptAsync(admin, "o@lgu.test", invoiceOnly.Id);
        await f.Users.AssignRolesAsync(delegateActor, other.Id, new AssignRolesRequest([invoiceOnly.Id]));
        var escalate = () => f.Users.AssignRolesAsync(delegateActor, other.Id, new AssignRolesRequest([finance]));
        (await escalate.Should().ThrowAsync<PortalException>()).Which.Message.Should().Contain("can't grant");
    }

    [Fact]
    public async Task User_cannot_change_own_roles()
    {
        var f = new Fixture();
        var (client, _, admin) = await f.NewClientAsync();
        var role = await f.Roles.CreateAsync(admin, null, new RoleRequest("Assigner", null, [Permissions.UsersView, Permissions.UsersAssignRoles]));
        var u = await f.InviteAndAcceptAsync(admin, "s@lgu.test", role.Id);
        var self = await f.ActorOfAsync(client, "s@lgu.test");

        var act = () => f.Users.AssignRolesAsync(self, u.Id, new AssignRolesRequest([role.Id]));

        (await act.Should().ThrowAsync<PortalException>()).Which.Message.Should().Contain("own roles");
    }

    [Fact]
    public async Task A_person_who_has_not_accepted_yet_has_no_roles_to_change_but_can_be_given_sites()
    {
        var f = new Fixture();
        var (client, _, admin) = await f.NewClientAsync();
        var site = await f.Agency.AddSiteAsync(f.AgencyActor, client.Id, new SiteRequest("S1", "Site 1", null));
        var pending = await f.Users.InviteAsync(admin, null, new InviteUserRequest("p@lgu.test", "P", [f.Tenant.RoleId("Client Executive")], null, false));

        var roles = () => f.Users.AssignRolesAsync(admin, pending.Id, new AssignRolesRequest([f.Tenant.RoleId("Finance Manager")]));
        (await roles.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(409);

        var withSites = await f.Users.AssignSitesAsync(admin, pending.Id, new AssignSitesRequest([site.Id]));
        withSites.SiteIds.Should().Equal(site.Id);
        withSites.InvitePending.Should().BeTrue();
    }

    [Fact]
    public async Task The_user_list_shows_members_and_waiting_invitations_with_their_roles_and_sites()
    {
        var f = new Fixture();
        var (client, _, admin) = await f.NewClientAsync();
        var site = await f.Agency.AddSiteAsync(f.AgencyActor, client.Id, new SiteRequest("S1", "Site 1", null));
        var exec = f.Tenant.RoleId("Client Executive");
        await f.InviteAndAcceptAsync(admin, "m@lgu.test", exec);
        await f.Users.InviteAsync(admin, null, new InviteUserRequest("w@lgu.test", "Waiting", [exec], [site.Id], false));

        var list = await f.Users.ListAsync(admin, null);

        list.Should().HaveCount(3);
        list.Single(u => u.Email == "admin@lgu.test").Should().Match<UserDto>(u => u.IsClientAdmin && !u.InvitePending && u.IsActive);
        list.Single(u => u.Email == "m@lgu.test").Should().Match<UserDto>(u => !u.IsClientAdmin && !u.InvitePending && u.RoleIds.Contains(exec));
        var waiting = list.Single(u => u.Email == "w@lgu.test");
        waiting.InvitePending.Should().BeTrue();
        waiting.SiteIds.Should().Equal(site.Id);
    }

    [Fact]
    public async Task Last_client_admin_cannot_be_demoted_or_deactivated()
    {
        var f = new Fixture();
        var (_, adminUser, _) = await f.NewClientAsync();
        // Removing Client Admin would leave them with no role at all.
        var demote = () => f.Users.SetClientAdminAsync(f.AgencyActor, adminUser.Id, false);
        (await demote.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(409);
        var deactivate = () => f.Users.SetActiveAsync(f.AgencyActor, adminUser.Id, false);
        (await deactivate.Should().ThrowAsync<PortalException>()).Which.Message.Should().Contain("Client Admin");
    }

    [Fact]
    public async Task Making_someone_a_client_admin_and_back_changes_only_that_role()
    {
        var f = new Fixture();
        var (client, _, admin) = await f.NewClientAsync();
        var finance = f.Tenant.RoleId("Finance Manager");
        var u = await f.InviteAndAcceptAsync(admin, "x@lgu.test", finance);

        var promoted = await f.Users.SetClientAdminAsync(admin, u.Id, true);
        promoted.IsClientAdmin.Should().BeTrue();
        promoted.RoleIds.Should().Contain(finance);
        (await f.ActorOfAsync(client, "x@lgu.test")).IsClientAdmin.Should().BeTrue();

        var demoted = await f.Users.SetClientAdminAsync(admin, u.Id, false);
        demoted.IsClientAdmin.Should().BeFalse();
        demoted.RoleIds.Should().Equal(finance);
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
        var u = await f.Users.InviteAsync(admin, null, new InviteUserRequest("v@lgu.test", "V", [f.Tenant.RoleId("Site Supervisor")], [s1.Id], false));
        var member = f.Member(client, await f.Db.Users.FirstAsync(x => x.Id == u.Id));

        (await f.Agency.ListSitesAsync(member, null)).Select(s => s.Code).Should().Equal("S1");
        (await f.Agency.ListSitesAsync(admin, null)).Should().HaveCount(2);
    }

    [Fact]
    public async Task Role_change_applies_to_the_very_next_refresh_without_signing_in_again()
    {
        var f = new Fixture();
        var (_, _, admin) = await f.NewClientAsync();
        var exec = f.Tenant.RoleId("Client Executive");
        var u = await f.Users.InviteAsync(admin, null, new InviteUserRequest("w@lgu.test", "W", [f.Tenant.RoleId("Finance Manager")], null, false));
        var session = await f.Auth.AcceptInviteAsync(new AcceptInviteRequest(f.Tenant.LastToken, "Passw0rd!long"), null);
        session.User.Permissions.Should().NotContain(Permissions.TimeLogsSignoff);

        await f.Users.AssignRolesAsync(admin, u.Id, new AssignRolesRequest([exec]));

        var refreshed = await f.Auth.RefreshAsync(new RefreshRequest(session.RefreshToken));
        refreshed.User.Permissions.Should().Contain(Permissions.TimeLogsSignoff);
        refreshed.RefreshToken.Should().NotBe(session.RefreshToken);
    }

    [Fact]
    public async Task Custom_role_can_be_edited_and_deleted_only_when_unused()
    {
        var f = new Fixture();
        var (_, _, admin) = await f.NewClientAsync();
        var role = await f.Roles.CreateAsync(admin, null, new RoleRequest("Viewer", null, [Permissions.InvoicesView]));
        var updated = await f.Roles.UpdateAsync(admin, null, role.Id, new RoleRequest("Viewer+", "more", [Permissions.InvoicesView, Permissions.PaymentsView]));
        updated.Permissions.Should().BeEquivalentTo([Permissions.InvoicesView, Permissions.PaymentsView]);
        updated.IsBuiltIn.Should().BeFalse();

        var user = await f.Users.InviteAsync(admin, null, new InviteUserRequest("r@lgu.test", "R", [role.Id], null, false));
        await f.Auth.AcceptInviteAsync(new AcceptInviteRequest(f.Tenant.LastToken, "Passw0rd!long"), null);
        var inUse = () => f.Roles.DeleteAsync(admin, null, role.Id);
        (await inUse.Should().ThrowAsync<PortalException>()).Which.Message.Should().Contain("still assigned");

        await f.Users.AssignRolesAsync(admin, user.Id, new AssignRolesRequest([f.Tenant.RoleId("Client Executive")]));
        await f.Roles.DeleteAsync(admin, null, role.Id);
        (await f.Roles.ListAsync(admin, null)).Should().NotContain(r => r.Id == role.Id);
    }

    [Fact]
    public async Task Built_in_roles_are_listed_with_portal_permission_keys_and_cannot_be_edited()
    {
        var f = new Fixture();
        var (_, _, admin) = await f.NewClientAsync();

        var roles = await f.Roles.ListAsync(admin, null);

        var finance = roles.Single(r => r.Name == "Finance Manager");
        finance.IsBuiltIn.Should().BeTrue();
        finance.Permissions.Should().Contain([Permissions.InvoicesView, Permissions.PaymentsSubmitProof]).And.NotContain(Permissions.UsersInvite);
        var edit = () => f.Roles.UpdateAsync(admin, null, finance.Id, new RoleRequest("Finance Manager", null, [Permissions.InvoicesView]));
        (await edit.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(409);
        var delete = () => f.Roles.DeleteAsync(admin, null, finance.Id);
        (await delete.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(409);
    }

    [Fact]
    public async Task Agency_staff_manage_a_clients_roles_by_naming_the_client()
    {
        var f = new Fixture();
        var (client, _, _) = await f.NewClientAsync();

        var role = await f.Roles.CreateAsync(f.AgencyActor, client.Id, new RoleRequest("Auditor", null, [Permissions.TimeLogsView]));
        await f.Roles.UpdateAsync(f.AgencyActor, client.Id, role.Id, new RoleRequest("Auditor 2", null, [Permissions.TimeLogsView, Permissions.TimeLogsExport]));
        (await f.Roles.ListAsync(f.AgencyActor, client.Id)).Should().Contain(r => r.Name == "Auditor 2");
        await f.Roles.DeleteAsync(f.AgencyActor, client.Id, role.Id);

        var noClient = () => f.Roles.UpdateAsync(f.AgencyActor, null, role.Id, new RoleRequest("x", null, []));
        await noClient.Should().ThrowAsync<PortalException>();
    }
}

/// <summary>Sign-in goes through the identity service; Tenant Service decides who is one of the portal's users and what they may do.</summary>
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
    }

    [Fact]
    public async Task The_invitation_page_shows_who_and_where_before_asking_for_anything()
    {
        var f = new Fixture();
        var (client, _, admin) = await f.NewClientAsync();
        (await f.Auth.PreviewInviteAsync(f.Tenant.LastToken))!.Valid.Should().BeFalse("the first admin has already accepted, so the link is spent");

        await f.Users.InviteAsync(admin, null, new InviteUserRequest("new@lgu.test", "New Person", [f.Tenant.RoleId("Client Executive")], null, false));
        var preview = await f.Auth.PreviewInviteAsync(f.Tenant.LastToken);

        preview.Should().Be(new InvitePreviewDto("new@lgu.test", "New Person", client.Name, "Agency", true, false));
        (await f.Auth.PreviewInviteAsync("nope")).Should().BeNull();
        (await f.Auth.PreviewInviteAsync(null)).Should().BeNull();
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
    public async Task An_invited_person_who_already_has_a_login_uses_it_and_gets_their_waiting_row()
    {
        var f = new Fixture();
        var (_, _, admin) = await f.NewClientAsync();
        var existing = f.Identity.AddAccount("both@lgu.test", "Their0wn!password");
        var invited = await f.Users.InviteAsync(admin, null, new InviteUserRequest("both@lgu.test", "Both", [f.Tenant.RoleId("Client Executive")], null, false));
        invited.InvitePending.Should().BeTrue();

        // The invitation cannot create a second login for the same email; their access is added and they are told to sign in.
        var accept = () => f.Auth.AcceptInviteAsync(new AcceptInviteRequest(f.Tenant.LastToken, Password), null);
        var refused = (await accept.Should().ThrowAsync<PortalException>()).Which;
        refused.Status.Should().Be(409);
        refused.Message.Should().Contain("Sign in");
        var clientId = (await f.Db.Users.AsNoTracking().FirstAsync(u => u.Id == invited.Id)).ClientId;
        f.Tenant.IsMember(existing, clientId).Should().BeTrue();

        var login = await f.Auth.LoginAsync(new LoginRequest("both@lgu.test", "Their0wn!password"), null);

        login.User.Id.Should().Be(invited.Id);
        (await f.Db.Users.AsNoTracking().FirstAsync(u => u.Id == invited.Id)).AuthUserId.Should().Be(existing);
    }

    [Fact]
    public async Task A_deactivated_user_cannot_sign_in_or_refresh()
    {
        var f = new Fixture();
        var (_, _, admin) = await f.NewClientAsync();
        var u = await f.InviteAndAcceptAsync(admin, "x@lgu.test", f.Tenant.RoleId("Client Executive"));
        var session = await f.Identity.LoginAsync("x@lgu.test", Password);

        await f.Users.SetActiveAsync(admin, u.Id, false);

        var login = () => f.Auth.LoginAsync(new LoginRequest("x@lgu.test", Password), null);
        (await login.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
        var refresh = () => f.Auth.RefreshAsync(new RefreshRequest(session.RefreshToken));
        (await refresh.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(401);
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
    public async Task Someone_in_several_clients_signs_in_to_the_one_they_choose_and_is_offered_the_rest()
    {
        var f = new Fixture();
        var (clientA, _, adminA) = await f.NewClientAsync("AAA");
        var (clientB, _, adminB) = await f.NewClientAsync("BBB");
        await f.InviteAndAcceptAsync(adminA, "both@x.test", f.Tenant.RoleId("Client Executive"));
        await f.Users.InviteAsync(adminB, null, new InviteUserRequest("both@x.test", "Both", [f.Tenant.RoleId("Finance Manager")], null, false));
        // They already have a login (from client A), so accepting only adds access and says to sign in.
        var accept = () => f.Auth.AcceptInviteAsync(new AcceptInviteRequest(f.Tenant.LastToken, null), null);
        (await accept.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(409);

        var first = await f.Auth.LoginAsync(new LoginRequest("both@x.test", Password), null);
        var chosen = await f.Auth.LoginAsync(new LoginRequest("both@x.test", Password, clientB.Id), null);

        first.Clients!.Select(c => c.Id).Should().BeEquivalentTo([clientA.Id, clientB.Id]);
        first.User.ClientId.Should().Be(clientA.Id, "the first client by name when none is chosen");
        chosen.User.ClientId.Should().Be(clientB.Id);
        chosen.User.Permissions.Should().Contain(Permissions.InvoicesView).And.NotContain(Permissions.TimeLogsSignoff);
        chosen.User.Id.Should().NotBe(first.User.Id, "each client has its own row for the person");
        var notTheirs = () => f.Auth.LoginAsync(new LoginRequest("both@x.test", Password, Guid.NewGuid()), null);
        (await notTheirs.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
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
    public async Task Forgot_password_always_asks_the_identity_service_and_tells_the_caller_nothing()
    {
        var f = new Fixture();

        await f.Auth.ForgotPasswordAsync(new ForgotPasswordRequest("Admin@lgu.test"));
        await f.Auth.ForgotPasswordAsync(new ForgotPasswordRequest("nobody@lgu.test"));
        await f.Auth.ForgotPasswordAsync(new ForgotPasswordRequest("  "));

        // Whether an address has an account is the identity service's to know and never to reveal.
        f.Identity.ResetRequested.Should().Equal("admin@lgu.test", "nobody@lgu.test");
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
        var exec = f.Tenant.RoleId("Client Executive");
        var pending = await f.Users.InviteAsync(admin, null, new InviteUserRequest("p@lgu.test", "P", [exec], null, false));
        var sentBefore = f.Tenant.InvitationsSent;

        await f.Users.ResetAccessAsync(admin, pending.Id);
        f.Tenant.InvitationsSent.Should().Be(sentBefore + 1);
        f.Identity.ResetRequested.Should().BeEmpty();

        var active = await f.InviteAndAcceptAsync(admin, "a@lgu.test", exec);
        await f.Users.ResetAccessAsync(admin, active.Id);
        f.Identity.ResetRequested.Should().Equal("a@lgu.test");
    }
}
