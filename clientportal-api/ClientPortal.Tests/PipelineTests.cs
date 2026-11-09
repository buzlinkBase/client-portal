using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using ClientPortal.Api.Security;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Core.Services;
using ClientPortal.Core.Services.Dtr;
using ClientPortal.Domain.Entities;
using ClientPortal.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

namespace ClientPortal.Tests;

/// <summary>The real application, in memory: same middleware, authentication, rate limits and controllers, with an in-memory database and captured email.</summary>
public sealed class PortalFactory : WebApplicationFactory<Program>
{
    public CapturingEmail Email { get; } = new();

    /// <summary>Stands in for AuthApi: the accounts behind the logins, and the keys its tokens are signed with.</summary>
    public FakeIdentity Identity { get; } = new();

    /// <summary>Stands in for Tenant Service (who belongs to each client, their roles) and for Auth Service's invitations.</summary>
    public FakeTenant Tenant { get; }
    private readonly string _database = Guid.NewGuid().ToString();
    /// <summary>Sign-in attempts allowed per minute; set before the first request.</summary>
    public int AuthLimit { get; init; } = 50;

    /// <summary>The login of the agency's staff member whose HRIS token <see cref="AgencyToken"/> mints.</summary>
    public Guid AgencyAccount { get; } = Guid.NewGuid();

    public PortalFactory()
    {
        Tenant = new FakeTenant(Identity);
        Tenant.AgencyAccounts.Add(AgencyAccount);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Not Development: user secrets on a developer machine must not leak in, and the production start-up checks run for real.
        builder.UseEnvironment("Testing");
        // UseSetting, not ConfigureAppConfiguration: the app reads its settings while it is being built, before the latter is applied.
        var settings = new Dictionary<string, string>
        {
            ["ClientAuth:ServiceKey"] = "test-service-key",
            ["Hub:TicketKey"] = "test-hub-ticket-key",
            ["TenantService:ApiKey"] = "test-api-key",
            ["TenantService:Url"] = "https://tenant.example.test",
            ["Email:LogOnly"] = "true",
            ["Portal:RunBackgroundJobs"] = "false",
            ["Portal:PortalBaseUrl"] = "https://portal.example.test",
            ["Portal:AuthRateLimitPerMinute"] = AuthLimit.ToString(),
            ["ConnectionStrings:PortalConnection"] = "Server=unused;Database=unused",
            ["AgencyAuth:AuthServiceUrl"] = "https://auth.example.test",
            ["Cors:Origins:0"] = "https://portal.example.test",
        };
        foreach (var (key, value) in settings)
            builder.UseSetting(key, value);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<PortalDbContext>>();
            services.RemoveAll(typeof(IDbContextOptionsConfiguration<PortalDbContext>));
            services.AddDbContext<PortalDbContext>(o => o.UseInMemoryDatabase(_database));
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Email);
            services.RemoveAll<IIdentityProvider>();
            services.AddSingleton<IIdentityProvider>(Identity);
            services.RemoveAll<ITenantAccess>();
            services.AddSingleton<ITenantAccess>(Tenant);
            services.RemoveAll<IInvitations>();
            services.AddSingleton<IInvitations>(Tenant);
            services.RemoveAll<ISigningKeyResolver>();
            services.AddSingleton<ISigningKeyResolver>(Identity);
        });
    }

    public Guid AgencyId { get; } = Guid.NewGuid();
    public Actor AgencyActor => new(AgencyId, null, AgencyAccount, "agency", true, false, new HashSet<string>(), AgencyPermissions.All.ToHashSet(), AgencyAccount);

    public async Task<T> WithScopeAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    /// <summary>A client with an accepted admin, signed in over HTTP. Returns the client id, the admin's access token and refresh token.</summary>
    public async Task<(Guid ClientId, string Access, string Refresh)> SignedInClientAdminAsync(HttpClient http, string code = "LGU")
    {
        // As in production: HRIS has the client, and inviting its first admin makes the portal's copy under the same id.
        var hris = new HrisClientRef(Guid.NewGuid(), code, code + " Corp");
        await WithScopeAsync(sp => sp.GetRequiredService<IClientUserService>().InviteAsync(AgencyActor, null,
            new InviteUserRequest($"admin@{code}.test", "Admin", null, null, true, hris)));
        var client = new { Id = hris.Id };
        var token = Tenant.LastToken;
        var response = await http.PostAsJsonAsync("/api/v1/auth/accept-invite", new { token, password = "Passw0rd!long" });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        return (client.Id, data.GetProperty("accessToken").GetString()!, data.GetProperty("refreshToken").GetString()!);
    }

    /// <summary>
    /// Tenant Service switches a person off and says so (what its <c>ClientMembershipChanged</c> event does for the portal's remembered answer),
    /// without any rule such as "a client keeps its last admin" getting in the way.
    /// </summary>
    public void DeactivateAnnounced(string email, Guid clientId)
    {
        var account = Identity.AccountOf(email)!.Value;
        Tenant.SetActiveDirect(account, clientId, false);
        Services.GetRequiredService<ClientAccessCache>().Invalidate(account, clientId);
    }

    /// <summary>An HRIS (agency staff) token as AuthApi issues it: the HRIS audience, the company in <c>tenantId</c>, roles and permissions as claims.</summary>
    public string AgencyToken(string? role = "Owner", params string[] permissions)
    {
        var claims = new List<Claim> { new("tenantId", AgencyId.ToString()) };
        if (role is not null)
            claims.Add(new Claim("role", role));
        claims.AddRange(permissions.Select(p => new Claim("permission", p)));
        return Identity.Mint(AgencyAccount, "staff@agency.test", FakeIdentity.AgencyAudience, extra: claims);
    }
}

public class PipelineTests : IClassFixture<PortalFactory>
{
    private readonly PortalFactory _factory;
    private readonly HttpClient _http;

    public PipelineTests(PortalFactory factory)
    {
        _factory = factory;
        _http = factory.CreateClient();
    }

    private static HttpRequestMessage Get(string url, string? bearer = null, string? apiKey = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (bearer is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        if (apiKey is not null) request.Headers.Add("X-Api-Key", apiKey);
        return request;
    }

    [Fact]
    public async Task Health_endpoints_answer_without_signing_in()
    {
        (await _http.GetAsync("/health")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _http.GetAsync("/health/ready")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Every_response_carries_the_security_headers()
    {
        var response = await _http.GetAsync("/api/v1/users");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");
        response.Headers.GetValues("X-Frame-Options").Should().Equal("DENY");
        response.Headers.GetValues("Referrer-Policy").Should().Equal("no-referrer");
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        response.Headers.GetValues("Content-Security-Policy").Single().Should().Contain("default-src 'none'");
    }

    [Theory]
    [InlineData("/api/v1/users")]
    [InlineData("/api/v1/invoices")]
    [InlineData("/api/v1/dtr?from=2026-10-01&to=2026-10-02")]
    [InlineData("/api/v1/clients")]
    [InlineData("/api/v1/portal/invoices")]
    [InlineData("/api/v1/vault/guards")]
    public async Task Protected_endpoints_refuse_anonymous_callers(string url) =>
        (await _http.SendAsync(Get(url))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

    [Fact]
    public async Task Forged_expired_wrong_audience_and_wrong_issuer_tokens_are_refused()
    {
        var f = _factory.Identity;
        var someone = Guid.NewGuid();
        // Same key id as the real key, but a different key: the signature cannot verify.
        var impostor = new RsaSecurityKey(System.Security.Cryptography.RSA.Create(2048)) { KeyId = f.Key.KeyId };
        var tokens = new[]
        {
            f.Mint(someone, "a@x.test", key: impostor),
            f.Mint(someone, "a@x.test", expires: DateTime.UtcNow.AddMinutes(-5)),
            f.Mint(someone, "a@x.test", audience: "Somebody.Else"),
            f.Mint(someone, "a@x.test", issuer: "Evil"),
            "garbage",
        };

        foreach (var token in tokens)
            (await _http.SendAsync(Get("/api/v1/users", token))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_valid_token_for_somebody_the_portal_does_not_know_is_refused()
    {
        // An HRIS employee's login is a perfectly good AuthApi account, but not a portal user.
        var stranger = _factory.Identity.AddAccount("employee@hris.test", "Passw0rd!long");
        var token = _factory.Identity.Mint(stranger, "employee@hris.test");

        (await _http.SendAsync(Get("/api/v1/users", token))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Deactivating_a_user_cuts_off_their_live_token_on_the_next_request()
    {
        var (clientId, access, _) = await _factory.SignedInClientAdminAsync(_http, "DDD");
        (await _http.SendAsync(Get("/api/v1/users", access))).StatusCode.Should().Be(HttpStatusCode.OK);

        _factory.DeactivateAnnounced("admin@ddd.test", clientId);

        (await _http.SendAsync(Get("/api/v1/users", access))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_change_made_through_the_api_applies_to_the_very_next_request()
    {
        var (clientId, adminAccess, _) = await _factory.SignedInClientAdminAsync(_http, "HHH");
        var viewer = await _factory.WithScopeAsync(sp => sp.GetRequiredService<IClientUserService>().InviteAsync(
            _factory.AgencyActor, clientId, new InviteUserRequest("viewer@hhh.test", "Viewer", [_factory.Tenant.RoleId("Client Executive")], null, false)));
        (await _http.PostAsJsonAsync("/api/v1/auth/accept-invite", new { token = _factory.Tenant.LastToken, password = "Passw0rd!long" })).EnsureSuccessStatusCode();
        var viewerAccess = _factory.Identity.Mint(_factory.Identity.AccountOf("viewer@hhh.test")!.Value, "viewer@hhh.test");
        (await _http.SendAsync(Get("/api/v1/users", viewerAccess))).StatusCode.Should().Be(HttpStatusCode.OK);

        // The admin takes the viewer's access away; their still-valid token stops working at once.
        var off = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/users/{viewer.Id}/active") { Content = JsonContent.Create(new { active = false }) };
        off.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminAccess);
        (await _http.SendAsync(off)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await _http.SendAsync(Get("/api/v1/users", viewerAccess))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Someone_in_several_clients_says_which_one_a_request_is_for()
    {
        var (clientA, accessA, _) = await _factory.SignedInClientAdminAsync(_http, "JJA");
        var (clientB, _, _) = await _factory.SignedInClientAdminAsync(_http, "JJB");
        // A's admin is also invited to B.
        await _factory.WithScopeAsync(sp => sp.GetRequiredService<IClientUserService>().InviteAsync(
            _factory.AgencyActor, clientB, new InviteUserRequest("admin@jja.test", "Admin", [_factory.Tenant.RoleId("Finance Manager")], null, false)));
        await _http.PostAsJsonAsync("/api/v1/auth/accept-invite", new { token = _factory.Tenant.LastToken, password = "Passw0rd!long" });

        // Two memberships and no choice made: the portal won't guess.
        (await _http.SendAsync(Get("/api/v1/users", accessA))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var chooseA = Get("/api/v1/users", accessA);
        chooseA.Headers.Add("X-Client-Id", clientA.ToString());
        (await _http.SendAsync(chooseA)).StatusCode.Should().Be(HttpStatusCode.OK);

        // In B they are only a Finance Manager: no user administration there.
        var chooseB = Get("/api/v1/users", accessA);
        chooseB.Headers.Add("X-Client-Id", clientB.ToString());
        (await _http.SendAsync(chooseB)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var notTheirs = Get("/api/v1/users", accessA);
        notTheirs.Headers.Add("X-Client-Id", Guid.NewGuid().ToString());
        (await _http.SendAsync(notTheirs)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var garbage = Get("/api/v1/users", accessA);
        garbage.Headers.Add("X-Client-Id", "not-a-guid");
        (await _http.SendAsync(garbage)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task When_tenant_service_is_down_people_get_a_503_not_a_sign_out()
    {
        var (clientId, access, _) = await _factory.SignedInClientAdminAsync(_http, "KKK");
        _factory.Services.GetRequiredService<ClientAccessCache>().InvalidateClient(clientId);
        _factory.Tenant.Outage = true;
        try
        {
            (await _http.SendAsync(Get("/api/v1/users", access))).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        }
        finally
        {
            _factory.Tenant.Outage = false;
        }
        (await _http.SendAsync(Get("/api/v1/users", access))).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_invitation_page_can_preview_a_link_without_signing_in()
    {
        var (clientId, _, _) = await _factory.SignedInClientAdminAsync(_http, "LLL");
        await _factory.WithScopeAsync(sp => sp.GetRequiredService<IClientUserService>().InviteAsync(
            _factory.AgencyActor, clientId, new InviteUserRequest("new@lll.test", "New", [_factory.Tenant.RoleId("Finance Manager")], null, false)));

        var preview = await _http.GetAsync($"/api/v1/auth/invite-preview?token={_factory.Tenant.LastToken}");
        var unknown = await _http.GetAsync("/api/v1/auth/invite-preview?token=nope");

        preview.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await preview.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        (data.GetProperty("email").GetString(), data.GetProperty("valid").GetBoolean()).Should().Be(("new@lll.test", true));
        unknown.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Deactivating_a_client_cuts_off_all_its_users()
    {
        var (clientId, access, _) = await _factory.SignedInClientAdminAsync(_http, "EEE");

        await _factory.WithScopeAsync(sp => sp.GetRequiredService<IAgencyClientService>().SetActiveAsync(_factory.AgencyActor, clientId, false));

        (await _http.SendAsync(Get("/api/v1/users", access))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Claims_a_client_token_brings_along_never_widen_what_the_user_may_do()
    {
        var (clientId, _, _) = await _factory.SignedInClientAdminAsync(_http, "FFF");
        // A plain member with no permissions, and a token that claims to be an admin of another client with every permission.
        var member = await _factory.WithScopeAsync(async sp =>
        {
            // Site Supervisor holds no user-administration permission.
            var dto = await sp.GetRequiredService<IClientUserService>().InviteAsync(
                _factory.AgencyActor, clientId, new InviteUserRequest("plain@fff.test", "Plain", [_factory.Tenant.RoleId("Site Supervisor")], null, false));
            return dto;
        });
        var token = _factory.Tenant.LastToken;
        var accepted = await _http.PostAsJsonAsync("/api/v1/auth/accept-invite", new { token, password = "Passw0rd!long" });
        accepted.StatusCode.Should().Be(HttpStatusCode.OK);
        var account = _factory.Identity.AccountOf("plain@fff.test")!.Value;
        var lying = _factory.Identity.Mint(account, "plain@fff.test", extra:
        [
            new Claim("adm", "true"), new Claim("client", Guid.NewGuid().ToString()), new Claim("agency", Guid.NewGuid().ToString()),
            new Claim("perm", "users:view"), new Claim("cp_kind", "agency"),
        ]);

        // No users:view in truth, so the list is closed whatever the token says.
        (await _http.SendAsync(Get("/api/v1/users", lying))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        _ = member;
    }

    [Fact]
    public async Task Agency_tokens_reach_agency_endpoints_only_with_the_right_permission()
    {
        (await _http.SendAsync(Get("/api/v1/clients", _factory.AgencyToken()))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _http.SendAsync(Get("/api/v1/clients", _factory.AgencyToken(role: null, AgencyPermissions.ManageClients)))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _http.SendAsync(Get("/api/v1/clients", _factory.AgencyToken(role: null, AgencyPermissions.OperationsView)))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _http.SendAsync(Get("/api/v1/clients", _factory.AgencyToken(role: "Member")))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_client_user_cannot_use_a_token_with_the_hris_audience()
    {
        var (_, _, _) = await _factory.SignedInClientAdminAsync(_http, "GGG");
        var account = _factory.Identity.AccountOf("admin@ggg.test")!.Value;
        // The same person's account id, but presented as an HRIS token: no company, no permissions, no entry.
        var asHris = _factory.Identity.Mint(account, "admin@ggg.test", FakeIdentity.AgencyAudience);

        var response = await _http.SendAsync(Get("/api/v1/users", asHris));

        response.StatusCode.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_client_user_signs_in_over_http_and_reads_only_its_own_data()
    {
        var (clientId, access, _) = await _factory.SignedInClientAdminAsync(_http, "AAA");

        var users = await _http.SendAsync(Get("/api/v1/users", access));
        users.StatusCode.Should().Be(HttpStatusCode.OK);
        var rows = (await users.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        rows.GetArrayLength().Should().Be(1);
        rows[0].GetProperty("email").GetString().Should().Be("admin@aaa.test");

        // Naming another client's id does not widen what a client user can see.
        (await _http.SendAsync(Get($"/api/v1/users?clientId={Guid.NewGuid()}", access))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        // Agency-only areas are closed to a client token.
        (await _http.SendAsync(Get("/api/v1/clients", access))).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized);
        (await _http.SendAsync(Get("/api/v1/integration-sources", access))).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized);
        _ = clientId;
    }

    [Fact]
    public async Task Refresh_rotates_the_token_and_the_old_one_stops_working()
    {
        var (_, _, refresh) = await _factory.SignedInClientAdminAsync(_http, "BBB");

        var first = await _http.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = refresh });
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        (await _http.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = refresh })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Wrong_passwords_get_the_same_answer_as_unknown_users()
    {
        await _factory.SignedInClientAdminAsync(_http, "CCC");

        var wrong = await _http.PostAsJsonAsync("/api/v1/auth/login", new { email = "admin@ccc.test", password = "nope-nope-nope" });
        var unknown = await _http.PostAsJsonAsync("/api/v1/auth/login", new { email = "nobody@ccc.test", password = "nope-nope-nope" });

        wrong.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        unknown.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await wrong.Content.ReadAsStringAsync()).Should().Be(await unknown.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task An_api_key_reaches_only_the_ingestion_endpoints()
    {
        var created = await _factory.WithScopeAsync(sp => sp.GetRequiredService<IIntegrationSourceService>().CreateAsync(_factory.AgencyActor, new CreateSourceRequest("Legacy system")));

        (await _http.SendAsync(Get("/api/v1/ingest/manpower"))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await _http.SendAsync(Get("/api/v1/ingest/manpower", apiKey: created.ApiKey + "0"))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await _http.SendAsync(Get("/api/v1/ingest/manpower", apiKey: created.ApiKey))).StatusCode.Should().Be(HttpStatusCode.OK);

        // The same key means nothing anywhere else.
        (await _http.SendAsync(Get("/api/v1/users", apiKey: created.ApiKey))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await _http.SendAsync(Get("/api/v1/invoices", apiKey: created.ApiKey))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Ingestion_accepts_a_batch_over_http_and_reports_it()
    {
        var created = await _factory.WithScopeAsync(sp => sp.GetRequiredService<IIntegrationSourceService>().CreateAsync(_factory.AgencyActor, new CreateSourceRequest("HRIS")));
        var request = new HttpRequestMessage(HttpMethod.Put, "/api/v1/ingest/clients") { Content = JsonContent.Create(new[] { new { externalId = "c1", code = "NEW", name = "New Client" } }) };
        request.Headers.Add("X-Api-Key", created.ApiKey);

        var response = await _http.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        (data.GetProperty("accepted").GetInt32(), data.GetProperty("rejected").GetInt32()).Should().Be((1, 0));
    }

    [Fact]
    public async Task Only_the_configured_origin_gets_a_cors_answer()
    {
        static HttpRequestMessage Preflight(string origin)
        {
            var request = new HttpRequestMessage(HttpMethod.Options, "/api/v1/users");
            request.Headers.Add("Origin", origin);
            request.Headers.Add("Access-Control-Request-Method", "GET");
            return request;
        }

        var allowed = await _http.SendAsync(Preflight("https://portal.example.test"));
        var evil = await _http.SendAsync(Preflight("https://evil.example.test"));

        allowed.Headers.TryGetValues("Access-Control-Allow-Origin", out var origin).Should().BeTrue();
        origin!.Single().Should().Be("https://portal.example.test");
        evil.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
    }
}

public class RateLimitTests
{
    [Fact]
    public async Task Repeated_sign_in_attempts_are_slowed_after_the_limit()
    {
        await using var factory = new PortalFactory { AuthLimit = 5 };
        var http = factory.CreateClient();
        var statuses = new List<HttpStatusCode>();

        for (var i = 0; i < 8; i++)
            statuses.Add((await http.PostAsJsonAsync("/api/v1/auth/login", new { email = "someone@x.test", password = "wrong-wrong-wrong" })).StatusCode);

        statuses.Take(5).Should().OnlyContain(s => s == HttpStatusCode.Unauthorized);
        statuses.Skip(5).Should().OnlyContain(s => s == HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task The_limit_answer_tells_the_caller_when_to_retry_in_the_usual_envelope()
    {
        await using var factory = new PortalFactory { AuthLimit = 1 };
        var http = factory.CreateClient();
        await http.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email = "a@x.test" });

        var limited = await http.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email = "a@x.test" });

        limited.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        limited.Headers.RetryAfter.Should().NotBeNull();
        (await limited.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetInt32().Should().Be(429);
    }

    [Fact]
    public async Task Other_endpoints_are_not_throttled_by_the_sign_in_limit()
    {
        await using var factory = new PortalFactory { AuthLimit = 1 };
        var http = factory.CreateClient();

        for (var i = 0; i < 5; i++)
            (await http.GetAsync("/health")).StatusCode.Should().Be(HttpStatusCode.OK);
    }
}

