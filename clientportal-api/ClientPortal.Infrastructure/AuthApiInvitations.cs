using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClientPortal.Core.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ClientPortal.Infrastructure;

/// <summary>
/// The portal's client for AuthApi's client-user invitations (<c>api/v1/portal/invitations</c>). Same service key as sign-in. Who may invite
/// whom is decided on the other side (it asks Tenant Service); a refusal comes back with its reason and status.
/// </summary>
public sealed class AuthApiInvitations(HttpClient http, IOptions<ClientAuthSettings> options, ILogger<AuthApiInvitations> logger) : IInvitations
{
    private const string Prefix = "api/v1/portal/invitations";
    private const string Unavailable = "Invitations are temporarily unavailable. Please try again shortly.";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // A 404 here means "no such invitation / link", which callers treat as an answer.
    private static readonly IReadOnlySet<HttpStatusCode> Refusals = new HashSet<HttpStatusCode>(ServiceCall.Refusals) { HttpStatusCode.NotFound };

    public async Task<InviteInfo> InviteAsync(
        Guid invitingAccount, Guid clientId, string email, string? fullName, IReadOnlyCollection<Guid> roleIds, CancellationToken ct = default) =>
        ToInvite(await SendAsync(HttpMethod.Post, Prefix, new { inviterUserId = invitingAccount, clientEntityId = clientId, email, fullName, roleIds }, ct));

    public async Task<IReadOnlyList<InviteInfo>> ListPendingAsync(Guid clientId, CancellationToken ct = default)
    {
        var data = await SendAsync(HttpMethod.Get, $"{Prefix}?clientEntityId={clientId}", null, ct);
        return data.ValueKind == JsonValueKind.Array ? data.EnumerateArray().Select(ToInvite).ToList() : [];
    }

    public async Task<InviteInfo> ResendAsync(Guid invitationId, Guid actingAccount, CancellationToken ct = default) =>
        ToInvite(await SendAsync(HttpMethod.Post, $"{Prefix}/{invitationId}/resend", new { actingUserId = actingAccount }, ct));

    public async Task RevokeAsync(Guid invitationId, Guid actingAccount, CancellationToken ct = default) =>
        await SendAsync(HttpMethod.Post, $"{Prefix}/{invitationId}/revoke", new { actingUserId = actingAccount }, ct);

    public async Task<InvitePreview?> PreviewAsync(string token, CancellationToken ct = default)
    {
        try
        {
            var data = await SendAsync(HttpMethod.Get, $"{Prefix}/preview?token={Uri.EscapeDataString(token ?? string.Empty)}", null, ct);
            return new InvitePreview(
                data.GetProperty("email").GetString() ?? string.Empty,
                Str(data, "name"),
                Str(data, "clientName") ?? string.Empty,
                Str(data, "companyName") ?? string.Empty,
                data.GetProperty("valid").GetBoolean(),
                data.GetProperty("accountExists").GetBoolean(),
                data.GetProperty("expiresAtUtc").GetDateTime().ToUniversalTime());
        }
        catch (PortalException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public async Task<AcceptedInvite> AcceptAsync(string token, string? fullName, string? password, CancellationToken ct = default)
    {
        var data = await SendAsync(HttpMethod.Post, $"{Prefix}/accept", new { token, fullName, password }, ct);
        return new AcceptedInvite(data.GetProperty("accountId").GetGuid(), data.GetProperty("clientEntityId").GetGuid(), data.GetProperty("accountCreated").GetBoolean());
    }

    private static InviteInfo ToInvite(JsonElement e) => new(
        e.GetProperty("id").GetGuid(),
        e.GetProperty("clientEntityId").GetGuid(),
        e.GetProperty("email").GetString() ?? string.Empty,
        Str(e, "name"),
        e.GetProperty("roleIds").EnumerateArray().Select(r => r.GetGuid()).ToList(),
        e.GetProperty("expiresAtUtc").GetDateTime().ToUniversalTime(),
        e.GetProperty("sentAtUtc").GetDateTime().ToUniversalTime());

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private async Task<JsonElement> SendAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        // AuthApi answers only the portal's server, which proves itself with the shared key on every call.
        if (string.IsNullOrWhiteSpace(options.Value.ServiceKey))
            throw new PortalException(Unavailable, 503);
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
            request.Content = JsonContent.Create(body, options: Json);
        request.Headers.Add("X-Portal-Key", options.Value.ServiceKey);
        return await ServiceCall.SendAsync(http, request, logger, $"AuthApi {method} {path}", Unavailable, Refusals, ct);
    }
}
