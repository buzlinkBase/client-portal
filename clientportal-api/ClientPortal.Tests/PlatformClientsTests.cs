using System.Net;
using System.Text;
using System.Text.Json;
using ClientPortal.Core.Abstractions;
using ClientPortal.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ClientPortal.Tests;

/// <summary>
/// The portal's clients for Tenant Service and for Auth Service's invitations: what they send, and how those services' answers (in their
/// usual envelope, with their real property names) and refusals come back.
/// </summary>
public class PlatformClientsTests
{
    private sealed class Stub(Func<HttpRequestMessage, string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Calls.Add((request, body));
            return respond(request, body);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static readonly Guid Client = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Account = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid Acting = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid Tenant = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid RoleA = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid PermA = Guid.Parse("66666666-6666-6666-6666-666666666666");

    private static (TenantServiceClient Client, Stub Handler) Tenants(Func<HttpRequestMessage, string, HttpResponseMessage> respond, string apiKey = "api-key")
    {
        var handler = new Stub(respond);
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://tenant.example.test/") };
        return (new TenantServiceClient(http, Options.Create(new TenantServiceSettings { ApiKey = apiKey }), NullLogger<TenantServiceClient>.Instance), handler);
    }

    private static (AuthApiInvitations Client, Stub Handler) Invites(Func<HttpRequestMessage, string, HttpResponseMessage> respond, string serviceKey = "svc-key")
    {
        var handler = new Stub(respond);
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://auth.example.test/") };
        return (new AuthApiInvitations(http, Options.Create(new ClientAuthSettings { ServiceKey = serviceKey }), NullLogger<AuthApiInvitations>.Instance), handler);
    }

    private static string Envelope(string data) => $$"""{"status":200,"message":"Success","data":{{data}}}""";

    private const string AccessJson = """
        {"clientEntityId":"11111111-1111-1111-1111-111111111111","clientName":"Acme","tenantId":"44444444-4444-4444-4444-444444444444","tenantName":"Agency",
         "status":"Active","roles":["Client Admin"],"permissions":["clientportal:Users:View","clientportal:Time Logs:View"],"isActive":true}
        """;

    // ── Tenant Service ───────────────────────────────────────────────────────

    [Fact]
    public async Task Resolve_reads_what_a_person_may_do_in_a_client_from_the_internal_endpoint()
    {
        var (client, handler) = Tenants((_, _) => Json(HttpStatusCode.OK, Envelope(AccessJson)));

        var info = await client.ResolveAsync(Account, Client);

        var (request, _) = handler.Calls.Single();
        request.Method.Should().Be(HttpMethod.Get);
        request.RequestUri!.AbsolutePath.Should().Be($"/api/v1/internal/client-access/accounts/{Account}/clients/{Client}");
        request.Headers.GetValues("X-Api-Key").Should().Equal("api-key");
        info.Should().NotBeNull();
        info!.ClientId.Should().Be(Client);
        info.AgencyId.Should().Be(Tenant);
        info.ClientName.Should().Be("Acme");
        info.IsActive.Should().BeTrue();
        info.IsClientAdmin.Should().BeTrue();
        info.Permissions.Should().Equal("clientportal:Users:View", "clientportal:Time Logs:View");
    }

    [Fact]
    public async Task Resolve_is_null_when_the_person_has_no_standing_there()
    {
        var (client, _) = Tenants((_, _) => Json(HttpStatusCode.NotFound, """{"status":404,"message":"Error","data":null}"""));

        (await client.ResolveAsync(Account, Client)).Should().BeNull();
    }

    [Fact]
    public async Task Listing_an_accounts_clients_reads_the_array()
    {
        var (client, handler) = Tenants((_, _) => Json(HttpStatusCode.OK, Envelope($"[{AccessJson},{AccessJson}]")));

        var list = await client.ListForAccountAsync(Account);

        list.Should().HaveCount(2);
        handler.Calls.Single().Request.RequestUri!.AbsolutePath.Should().Be($"/api/v1/internal/client-access/accounts/{Account}/clients");
    }

    [Fact]
    public async Task Upserting_a_client_puts_its_company_name_and_flag()
    {
        var (client, handler) = Tenants((_, _) => Json(HttpStatusCode.OK, Envelope("null")));

        await client.UpsertClientAsync(Tenant, Client, "hris-7", "Acme", active: false);

        var (request, body) = handler.Calls.Single();
        request.Method.Should().Be(HttpMethod.Put);
        request.RequestUri!.AbsolutePath.Should().Be($"/api/v1/internal/client-access/clients/{Client}");
        var json = JsonDocument.Parse(body).RootElement;
        (json.GetProperty("tenantId").GetGuid(), json.GetProperty("externalId").GetString(), json.GetProperty("name").GetString(), json.GetProperty("active").GetBoolean())
            .Should().Be((Tenant, "hris-7", "Acme", false));
    }

    [Fact]
    public async Task Members_are_listed_on_behalf_of_the_acting_person()
    {
        var (client, handler) = Tenants((_, _) => Json(HttpStatusCode.OK, Envelope($$"""
            [{"membershipId":"{{Guid.Empty}}","userId":"{{Account}}","fullName":"Ana Cruz","email":"ana@x.test","status":"Active",
              "roles":[{"id":"{{RoleA}}","name":"Client Admin"}]}]
            """)));

        var members = await client.ListMembersAsync(Acting, Client);

        var (request, _) = handler.Calls.Single();
        request.RequestUri!.AbsolutePath.Should().Be($"/api/v1/internal/clients/{Client}/members");
        request.Headers.GetValues("X-Acting-User-Id").Should().Equal(Acting.ToString());
        var member = members.Single();
        (member.AccountId, member.FullName, member.Email, member.IsActive).Should().Be((Account, "Ana Cruz", "ana@x.test", true));
        member.Roles.Should().Equal(new TenantRoleRef(RoleA, "Client Admin"));
    }

    [Fact]
    public async Task Changing_a_members_roles_status_and_removing_them_use_their_own_endpoints()
    {
        var (client, handler) = Tenants((_, _) => Json(HttpStatusCode.OK, Envelope("null")));
        var membership = Guid.NewGuid();

        await client.SetMemberRolesAsync(Acting, Client, membership, [RoleA]);
        await client.SetMemberActiveAsync(Acting, Client, membership, false);
        await client.RemoveMemberAsync(Acting, Client, membership);

        handler.Calls.Select(c => (c.Request.Method.Method, c.Request.RequestUri!.AbsolutePath)).Should().Equal(
            ("PUT", $"/api/v1/internal/clients/{Client}/members/{membership}/roles"),
            ("PATCH", $"/api/v1/internal/clients/{Client}/members/{membership}/status"),
            ("DELETE", $"/api/v1/internal/clients/{Client}/members/{membership}"));
        JsonDocument.Parse(handler.Calls[0].Body).RootElement.GetProperty("roleIds")[0].GetGuid().Should().Be(RoleA);
        JsonDocument.Parse(handler.Calls[1].Body).RootElement.GetProperty("status").GetString().Should().Be("Inactive");
        handler.Calls.Should().OnlyContain(c => c.Request.Headers.GetValues("X-Acting-User-Id").Single() == Acting.ToString());
    }

    private static string RoleJson(Guid id, string name, bool system) => $$"""
        {"id":"{{id}}","name":"{{name}}","description":"d","isSystemRole":{{(system ? "true" : "false")}},
         "permissions":[{"id":"{{PermA}}","module":"Client Users","feature":"Users","action":"View","code":"clientportal:Users:View"}]}
        """;

    [Fact]
    public async Task Roles_and_the_permission_catalog_are_read_with_their_codes()
    {
        var (client, handler) = Tenants((request, _) => Json(HttpStatusCode.OK, Envelope(request.RequestUri!.AbsolutePath.EndsWith("/permissions")
            ? $$"""[{"id":"{{PermA}}","module":"Client Users","feature":"Users","action":"View","code":"clientportal:Users:View"}]"""
            : $"[{RoleJson(RoleA, "Client Admin", true)}]")));

        var roles = await client.ListRolesAsync(Acting, Client);
        var permissions = await client.ListPermissionsAsync(Acting, Client);

        roles.Single().Should().Match<TenantRole>(r => r.Id == RoleA && r.IsSystemRole && r.Permissions.Count == 1 && r.Permissions[0].Code == "clientportal:Users:View");
        permissions.Should().Equal(new TenantPermission(PermA, "clientportal:Users:View"));
        handler.Calls.Select(c => c.Request.RequestUri!.AbsolutePath).Should().Equal(
            $"/api/v1/internal/clients/{Client}/roles", $"/api/v1/internal/clients/{Client}/roles/permissions");
    }

    [Fact]
    public async Task Creating_a_role_posts_it_then_reads_it_back_as_it_now_stands()
    {
        var created = Guid.NewGuid();
        var (client, handler) = Tenants((request, _) => request.Method == HttpMethod.Post
            ? Json(HttpStatusCode.OK, Envelope($$"""{"id":"{{created}}","name":"Auditor","description":"d"}"""))
            : Json(HttpStatusCode.OK, Envelope($"[{RoleJson(created, "Auditor", false)}]")));

        var role = await client.SaveRoleAsync(Acting, Client, null, "Auditor", "d", [PermA]);

        role.Id.Should().Be(created);
        role.IsSystemRole.Should().BeFalse();
        var post = handler.Calls[0];
        post.Request.Method.Should().Be(HttpMethod.Post);
        post.Request.RequestUri!.AbsolutePath.Should().Be($"/api/v1/internal/clients/{Client}/roles");
        JsonDocument.Parse(post.Body).RootElement.GetProperty("permissionIds")[0].GetGuid().Should().Be(PermA);
    }

    [Fact]
    public async Task Editing_and_deleting_a_role_use_its_id()
    {
        var (client, handler) = Tenants((request, _) => request.Method == HttpMethod.Get
            ? Json(HttpStatusCode.OK, Envelope($"[{RoleJson(RoleA, "Auditor", false)}]"))
            : Json(HttpStatusCode.OK, Envelope("null")));

        await client.SaveRoleAsync(Acting, Client, RoleA, "Auditor", null, [PermA]);
        await client.DeleteRoleAsync(Acting, Client, RoleA);

        handler.Calls.Select(c => (c.Request.Method.Method, c.Request.RequestUri!.AbsolutePath)).Should().Equal(
            ("PUT", $"/api/v1/internal/clients/{Client}/roles/{RoleA}"),
            ("GET", $"/api/v1/internal/clients/{Client}/roles"),
            ("DELETE", $"/api/v1/internal/clients/{Client}/roles/{RoleA}"));
    }

    [Fact]
    public async Task Importing_a_client_puts_its_roles_and_people_and_reads_the_report()
    {
        var (client, handler) = Tenants((_, _) => Json(HttpStatusCode.OK, Envelope("""
            {"rolesCreated":1,"rolesAlreadyThere":2,"membersGranted":3,"warnings":["a@x.test has no role to be given, so was not brought over."]}
            """)));

        var report = await client.ImportClientAsync(Client,
            [new LegacyRole("Night Auditor", "d", ["clientportal:Time Logs:View"])],
            [new LegacyMember(Account, "a@x.test", "Ana", true, ["Client Admin", "Night Auditor"])]);

        var (request, body) = handler.Calls.Single();
        request.Method.Should().Be(HttpMethod.Put);
        request.RequestUri!.AbsolutePath.Should().Be($"/api/v1/internal/client-access/clients/{Client}/import");
        request.Headers.GetValues("X-Api-Key").Should().Equal("api-key");
        var json = JsonDocument.Parse(body).RootElement;
        var role = json.GetProperty("customRoles")[0];
        (role.GetProperty("name").GetString(), role.GetProperty("permissionCodes")[0].GetString()).Should().Be(("Night Auditor", "clientportal:Time Logs:View"));
        var member = json.GetProperty("members")[0];
        (member.GetProperty("accountId").GetGuid(), member.GetProperty("email").GetString(), member.GetProperty("active").GetBoolean(), member.GetProperty("roleNames")[1].GetString())
            .Should().Be((Account, "a@x.test", true, "Night Auditor"));
        (report.RolesCreated, report.RolesAlreadyThere, report.MembersGranted).Should().Be((1, 2, 3));
        report.Warnings.Should().ContainSingle().Which.Should().Contain("no role");
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, 400)]
    [InlineData(HttpStatusCode.Forbidden, 403)]
    [InlineData(HttpStatusCode.NotFound, 404)]
    public async Task A_refusal_keeps_its_status_and_the_plain_reason_tenant_service_gave(HttpStatusCode status, int expected)
    {
        // Tenant Service's controllers answer with the message itself as the envelope's data.
        var (client, _) = Tenants((_, _) => Json(status, """{"status":400,"message":"Error","data":"A client must keep at least one active Client Admin."}"""));

        var act = () => client.SetMemberActiveAsync(Acting, Client, Guid.NewGuid(), false);

        var error = (await act.Should().ThrowAsync<PortalException>()).Which;
        error.Status.Should().Be(expected);
        error.Message.Should().Be("A client must keep at least one active Client Admin.");
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task Any_other_failure_is_unavailable_without_leaking_what_it_said(HttpStatusCode status)
    {
        var (client, _) = Tenants((_, _) => Json(status, """{"data":"System.Exception: Server=prod;Password=hunter2"}"""));

        var act = () => client.ListMembersAsync(Acting, Client);

        var error = (await act.Should().ThrowAsync<PortalException>()).Which;
        error.Status.Should().Be(503);
        error.Message.Should().NotContain("hunter2");
    }

    [Fact]
    public async Task An_unreachable_tenant_service_is_unavailable_and_without_a_key_nothing_is_sent()
    {
        var (down, _) = Tenants((_, _) => throw new HttpRequestException("connection refused"));
        (await ((Func<Task>)(() => down.ListForAccountAsync(Account))).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(503);

        var (keyless, handler) = Tenants((_, _) => Json(HttpStatusCode.OK, Envelope("[]")), apiKey: "");
        (await ((Func<Task>)(() => keyless.ListForAccountAsync(Account))).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(503);
        handler.Calls.Should().BeEmpty();
    }

    // ── Invitations (Auth Service) ───────────────────────────────────────────

    private static string InviteJson(Guid id) => $$"""
        {"id":"{{id}}","clientEntityId":"{{Client}}","email":"ana@x.test","name":"Ana","roleIds":["{{RoleA}}"],
         "expiresAtUtc":"2026-10-22T10:00:00Z","sentAtUtc":"2026-10-15T10:00:00Z"}
        """;

    [Fact]
    public async Task Inviting_posts_who_is_inviting_whom_to_which_client_with_the_service_key()
    {
        var id = Guid.NewGuid();
        var (client, handler) = Invites((_, _) => Json(HttpStatusCode.OK, Envelope(InviteJson(id))));

        var invite = await client.InviteAsync(Acting, Client, "ana@x.test", "Ana", [RoleA]);

        var (request, body) = handler.Calls.Single();
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri!.AbsolutePath.Should().Be("/api/v1/portal/invitations");
        request.Headers.GetValues("X-Portal-Key").Should().Equal("svc-key");
        var json = JsonDocument.Parse(body).RootElement;
        (json.GetProperty("inviterUserId").GetGuid(), json.GetProperty("clientEntityId").GetGuid(), json.GetProperty("email").GetString())
            .Should().Be((Acting, Client, "ana@x.test"));
        json.GetProperty("roleIds")[0].GetGuid().Should().Be(RoleA);
        invite.Should().BeEquivalentTo(new InviteInfo(id, Client, "ana@x.test", "Ana", [RoleA], new DateTime(2026, 10, 22, 10, 0, 0, DateTimeKind.Utc), new DateTime(2026, 10, 15, 10, 0, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public async Task Pending_invitations_are_listed_for_a_client()
    {
        var (client, handler) = Invites((_, _) => Json(HttpStatusCode.OK, Envelope($"[{InviteJson(Guid.NewGuid())},{InviteJson(Guid.NewGuid())}]")));

        (await client.ListPendingAsync(Client)).Should().HaveCount(2);

        handler.Calls.Single().Request.Method.Should().Be(HttpMethod.Get);
        handler.Calls.Single().Request.RequestUri!.PathAndQuery.Should().Be($"/api/v1/portal/invitations?clientEntityId={Client}");
    }

    [Fact]
    public async Task Resending_and_revoking_name_the_invitation_and_who_is_acting()
    {
        var id = Guid.NewGuid();
        var (client, handler) = Invites((_, _) => Json(HttpStatusCode.OK, Envelope(InviteJson(id))));

        await client.ResendAsync(id, Acting);
        await client.RevokeAsync(id, Acting);

        handler.Calls.Select(c => c.Request.RequestUri!.AbsolutePath).Should().Equal($"/api/v1/portal/invitations/{id}/resend", $"/api/v1/portal/invitations/{id}/revoke");
        handler.Calls.All(c => JsonDocument.Parse(c.Body).RootElement.GetProperty("actingUserId").GetGuid() == Acting).Should().BeTrue();
    }

    [Fact]
    public async Task Preview_reads_the_page_data_and_an_unknown_link_is_null()
    {
        var (client, handler) = Invites((_, _) => Json(HttpStatusCode.OK, Envelope("""
            {"email":"ana@x.test","name":"Ana","clientName":"Acme","companyName":"Agency","valid":true,"accountExists":false,"expiresAtUtc":"2026-10-22T10:00:00Z"}
            """)));

        var preview = await client.PreviewAsync("a b&c");

        handler.Calls.Single().Request.RequestUri!.Query.Should().Be("?token=a%20b%26c");
        preview.Should().Be(new InvitePreview("ana@x.test", "Ana", "Acme", "Agency", true, false, new DateTime(2026, 10, 22, 10, 0, 0, DateTimeKind.Utc)));

        var (unknown, _) = Invites((_, _) => new HttpResponseMessage(HttpStatusCode.NotFound));
        (await unknown.PreviewAsync("nope")).Should().BeNull();
    }

    [Fact]
    public async Task Accepting_sends_the_token_and_reads_who_got_access_to_what()
    {
        var (client, handler) = Invites((_, _) => Json(HttpStatusCode.OK, Envelope($$"""{"accountId":"{{Account}}","clientEntityId":"{{Client}}","accountCreated":true}""")));

        var accepted = await client.AcceptAsync("tok", "Ana", "Passw0rd!long");

        accepted.Should().Be(new AcceptedInvite(Account, Client, true));
        var (request, body) = handler.Calls.Single();
        request.RequestUri!.AbsolutePath.Should().Be("/api/v1/portal/invitations/accept");
        var json = JsonDocument.Parse(body).RootElement;
        (json.GetProperty("token").GetString(), json.GetProperty("fullName").GetString(), json.GetProperty("password").GetString()).Should().Be(("tok", "Ana", "Passw0rd!long"));
    }

    [Fact]
    public async Task An_invitation_refusal_keeps_its_status_and_reason_and_without_a_key_nothing_is_sent()
    {
        var (client, _) = Invites((_, _) => Json(HttpStatusCode.BadRequest, """{"status":400,"message":"Error","data":{"title":"x","detail":"You can't grant the 'Client Admin' role."}}"""));
        var refused = (await ((Func<Task>)(() => client.InviteAsync(Acting, Client, "a@x.test", null, [RoleA]))).Should().ThrowAsync<PortalException>()).Which;
        (refused.Status, refused.Message).Should().Be((400, "You can't grant the 'Client Admin' role."));

        var (keyless, handler) = Invites((_, _) => Json(HttpStatusCode.OK, Envelope("[]")), serviceKey: "");
        (await ((Func<Task>)(() => keyless.ListPendingAsync(Client))).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(503);
        handler.Calls.Should().BeEmpty();
    }
}
