using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClientPortal.Core.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ClientPortal.Infrastructure;

/// <summary>
/// Talks to the platform's AuthApi (<c>api/v1/portal/auth</c>) on behalf of the portal's server. AuthApi answers in its usual envelope
/// (<c>{status, message, data}</c>); on an error the reason is in <c>data.detail</c>. Its refusals are passed on with their own status so
/// a wrong password stays a 401 and a locked account says so; anything else becomes a plain "unavailable".
/// </summary>
public sealed class AuthApiIdentityProvider(HttpClient http, IOptions<ClientAuthSettings> options, IClientAddress address, ILogger<AuthApiIdentityProvider> logger) : IIdentityProvider
{
    private const string Prefix = "api/v1/portal/auth/";
    private const string Unavailable = "Sign-in is temporarily unavailable. Please try again shortly.";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IdentitySession> LoginAsync(string email, string password, CancellationToken ct = default) =>
        ToSession(await SendAsync("login", new { email, password }, ct));

    public async Task<IdentitySession> RefreshAsync(string refreshToken, CancellationToken ct = default) =>
        ToSession(await SendAsync("refresh", new { refreshToken }, ct));

    public async Task LogoutAsync(string refreshToken, CancellationToken ct = default) =>
        await SendAsync("logout", new { refreshToken }, ct);

    public async Task ForgotPasswordAsync(string email, CancellationToken ct = default) =>
        await SendAsync("forgot-password", new { email }, ct);

    public async Task ResetPasswordAsync(string email, string token, string newPassword, CancellationToken ct = default) =>
        await SendAsync("reset-password", new { email, token, newPassword }, ct);

    public async Task<EnsuredAccount> EnsureAccountAsync(string email, string fullName, string password, CancellationToken ct = default)
    {
        var data = await SendAsync("accounts", new { email, fullName, password }, ct);
        return new EnsuredAccount(data.GetProperty("accountId").GetGuid(), data.GetProperty("created").GetBoolean());
    }

    private static IdentitySession ToSession(JsonElement data) => new(
        data.GetProperty("accessToken").GetString()!,
        data.GetProperty("accessTokenExpiresAtUtc").GetDateTime().ToUniversalTime(),
        data.GetProperty("refreshToken").GetString()!,
        data.GetProperty("refreshTokenExpiresAtUtc").GetDateTime().ToUniversalTime(),
        data.GetProperty("accountId").GetGuid(),
        data.GetProperty("email").GetString() ?? string.Empty);

    /// <summary>Posts to AuthApi and returns the envelope's <c>data</c> (an empty object when there is none).</summary>
    private async Task<JsonElement> SendAsync(string path, object body, CancellationToken ct)
    {
        // AuthApi answers only the portal's server, which proves itself with the shared key on every call.
        if (string.IsNullOrWhiteSpace(options.Value.ServiceKey))
            throw new PortalException(Unavailable, 503);
        using var request = new HttpRequestMessage(HttpMethod.Post, Prefix + path) { Content = JsonContent.Create(body, options: Json) };
        request.Headers.Add("X-Portal-Key", options.Value.ServiceKey);
        // The person's own address, so AuthApi's rate limits count people and not this one server.
        if (address.Current is { Length: > 0 } clientAddress)
            request.Headers.Add("X-Portal-Client-Ip", clientAddress);

        return await ServiceCall.SendAsync(http, request, logger, $"AuthApi {path}", Unavailable, ServiceCall.Refusals, ct);
    }
}
