using System.Net;
using System.Text;
using System.Text.Json;
using ClientPortal.Core.Abstractions;
using ClientPortal.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ClientPortal.Tests;

/// <summary>The portal's client for AuthApi: what it sends, and how AuthApi's answers (and failures) come back.</summary>
public class IdentityProviderTests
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

    private sealed class FixedAddress(string? value) : IClientAddress
    {
        public string? Current { get; } = value;
    }

    private static (AuthApiIdentityProvider Provider, Stub Handler) Make(
        Func<HttpRequestMessage, string, HttpResponseMessage> respond, string serviceKey = "svc-key", string? clientAddress = "203.0.113.9")
    {
        var handler = new Stub(respond);
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://auth.example.test/") };
        var provider = new AuthApiIdentityProvider(http, Options.Create(new ClientAuthSettings { ServiceKey = serviceKey }), new FixedAddress(clientAddress), NullLogger<AuthApiIdentityProvider>.Instance);
        return (provider, handler);
    }

    private const string SessionJson = """
        {"status":200,"message":"Success","data":{"accessToken":"acc","accessTokenExpiresAtUtc":"2026-10-14T10:15:00Z",
        "refreshToken":"ref","refreshTokenExpiresAtUtc":"2026-10-21T10:00:00Z","accountId":"3f2b8d0e-2c3d-4d0f-9d0a-1b2c3d4e5f60","email":"ana@client.test","fullName":"Ana"}}
        """;

    [Fact]
    public async Task Login_posts_the_credentials_to_the_portal_endpoint_and_reads_the_session()
    {
        var (provider, handler) = Make((_, _) => Json(HttpStatusCode.OK, SessionJson));

        var session = await provider.LoginAsync("ana@client.test", "Secret!123");

        var (request, body) = handler.Calls.Single();
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri!.AbsolutePath.Should().Be("/api/v1/portal/auth/login");
        JsonDocument.Parse(body).RootElement.GetProperty("email").GetString().Should().Be("ana@client.test");
        JsonDocument.Parse(body).RootElement.GetProperty("password").GetString().Should().Be("Secret!123");
        request.Headers.GetValues("X-Portal-Key").Should().Equal("svc-key");
        request.Headers.GetValues("X-Portal-Client-Ip").Should().Equal("203.0.113.9");
        session.AccessToken.Should().Be("acc");
        session.RefreshToken.Should().Be("ref");
        session.AccountId.Should().Be(Guid.Parse("3f2b8d0e-2c3d-4d0f-9d0a-1b2c3d4e5f60"));
        session.AccessTokenExpiresAt.Should().Be(new DateTime(2026, 10, 14, 10, 15, 0, DateTimeKind.Utc));
        session.RefreshTokenExpiresAt.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public async Task Refresh_logout_forgot_and_reset_use_their_own_endpoints()
    {
        var (provider, handler) = Make((_, _) => Json(HttpStatusCode.OK, SessionJson));

        await provider.RefreshAsync("r1");
        await provider.LogoutAsync("r1");
        await provider.ForgotPasswordAsync("ana@client.test");
        await provider.ResetPasswordAsync("ana@client.test", "tok", "N3w!Passw0rd");

        handler.Calls.Select(c => c.Request.RequestUri!.AbsolutePath).Should().Equal(
            "/api/v1/portal/auth/refresh", "/api/v1/portal/auth/logout", "/api/v1/portal/auth/forgot-password", "/api/v1/portal/auth/reset-password");
        var reset = JsonDocument.Parse(handler.Calls[3].Body).RootElement;
        (reset.GetProperty("email").GetString(), reset.GetProperty("token").GetString(), reset.GetProperty("newPassword").GetString())
            .Should().Be(("ana@client.test", "tok", "N3w!Passw0rd"));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, 401)]
    [InlineData(HttpStatusCode.BadRequest, 400)]
    [InlineData(HttpStatusCode.Forbidden, 403)]
    [InlineData(HttpStatusCode.TooManyRequests, 429)]
    public async Task A_refusal_keeps_its_status_and_the_reason_authapi_gave(HttpStatusCode status, int expected)
    {
        var (provider, _) = Make((_, _) => Json(status, """{"status":401,"message":"Error","data":{"title":"x","detail":"Invalid email or password."}}"""));

        var act = () => provider.LoginAsync("ana@client.test", "wrong");

        var error = (await act.Should().ThrowAsync<PortalException>()).Which;
        error.Status.Should().Be(expected);
        error.Message.Should().Be("Invalid email or password.");
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task Any_other_failure_is_reported_as_unavailable_without_leaking_what_it_said(HttpStatusCode status)
    {
        var (provider, _) = Make((_, _) => Json(status, """{"data":{"detail":"System.Exception: connection string is Server=prod;Password=hunter2"}}"""));

        var act = () => provider.LoginAsync("ana@client.test", "x");

        var error = (await act.Should().ThrowAsync<PortalException>()).Which;
        error.Status.Should().Be(503);
        error.Message.Should().NotContain("hunter2").And.Contain("unavailable");
    }

    [Fact]
    public async Task An_unreachable_authapi_is_reported_as_unavailable()
    {
        var (provider, _) = Make((_, _) => throw new HttpRequestException("connection refused"));

        var act = () => provider.RefreshAsync("r");

        (await act.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(503);
    }

    [Fact]
    public async Task A_non_json_error_page_is_still_handled()
    {
        var (provider, _) = Make((_, _) => new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent("<html>bad gateway</html>") });

        var act = () => provider.LoginAsync("a@b.test", "x");

        (await act.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(503);
    }

    [Fact]
    public async Task A_refusal_without_a_reason_still_says_something()
    {
        var (provider, _) = Make((_, _) => new HttpResponseMessage(HttpStatusCode.Unauthorized));

        var act = () => provider.LoginAsync("a@b.test", "x");

        var error = (await act.Should().ThrowAsync<PortalException>()).Which;
        error.Status.Should().Be(401);
        error.Message.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Creating_an_account_presents_the_service_key_and_reads_the_result()
    {
        var (provider, handler) = Make((_, _) => Json(HttpStatusCode.OK, """{"status":200,"message":"Success","data":{"accountId":"3f2b8d0e-2c3d-4d0f-9d0a-1b2c3d4e5f60","created":true}}"""));

        var result = await provider.EnsureAccountAsync("new@client.test", "New Person", "Secret!123");

        result.Should().Be(new EnsuredAccount(Guid.Parse("3f2b8d0e-2c3d-4d0f-9d0a-1b2c3d4e5f60"), true));
        var (request, body) = handler.Calls.Single();
        request.RequestUri!.AbsolutePath.Should().Be("/api/v1/portal/auth/accounts");
        request.Headers.GetValues("X-Portal-Key").Should().Equal("svc-key");
        JsonDocument.Parse(body).RootElement.GetProperty("fullName").GetString().Should().Be("New Person");
    }

    [Fact]
    public async Task Without_a_service_key_nothing_is_sent_to_authapi()
    {
        var (provider, handler) = Make((_, _) => Json(HttpStatusCode.OK, "{}"), serviceKey: "");

        var accounts = () => provider.EnsureAccountAsync("new@client.test", "New", "Secret!123");
        var login = () => provider.LoginAsync("new@client.test", "x");

        (await accounts.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(503);
        (await login.Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(503);
        handler.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task Calls_without_a_known_client_address_carry_no_address_header()
    {
        var (provider, handler) = Make((_, _) => Json(HttpStatusCode.OK, SessionJson), clientAddress: null);

        await provider.LoginAsync("ana@client.test", "x");

        handler.Calls.Single().Request.Headers.Contains("X-Portal-Client-Ip").Should().BeFalse();
        handler.Calls.Single().Request.Headers.GetValues("X-Portal-Key").Should().Equal("svc-key");
    }

    [Fact]
    public async Task A_call_with_no_data_in_the_answer_is_fine_for_endpoints_that_return_nothing()
    {
        var (provider, _) = Make((_, _) => new HttpResponseMessage(HttpStatusCode.NoContent));

        await provider.LogoutAsync("r");
        await provider.ForgotPasswordAsync("a@b.test");
    }
}
