using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ClientPortal.Core.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace ClientPortal.Api.Security;

/// <summary>Who a hub connection is for: a person (their login) in one client of one agency.</summary>
public sealed record HubIdentity(Guid AccountId, Guid ClientId, Guid AgencyId);

public sealed class HubSettings
{
    public const string Section = "Hub";

    /// <summary>
    /// Secret that signs hub tickets. Every API instance must share it (a ticket is issued by one request and used by another). Without one, a
    /// random key is made at startup, which is only right for a single development server.
    /// </summary>
    public string TicketKey { get; set; } = string.Empty;

    public int TicketSeconds { get; set; } = 120;
}

/// <summary>
/// The browser can't hold the portal's tokens (they live in an httpOnly cookie on the web app's server), so it can't present one to the hub.
/// Instead the web app's server asks for a ticket on its behalf: a short-lived, signed statement of who the browser is, good only for opening a
/// hub connection. The hub carries nothing but "something changed, ask again" signals, so a ticket that is copied within its lifetime gains no data.
/// </summary>
public interface IHubTickets
{
    string Issue(HubIdentity identity);
    bool TryRead(string? ticket, out HubIdentity identity);
    int LifetimeSeconds { get; }
}

public sealed class HubTickets : IHubTickets
{
    private const string Version = "v1";
    private readonly byte[] _key;
    private readonly TimeProvider _clock;
    private readonly int _lifetime;

    public HubTickets(IOptions<HubSettings> options, TimeProvider clock)
    {
        _clock = clock;
        _lifetime = Math.Clamp(options.Value.TicketSeconds, 30, 600);
        _key = string.IsNullOrWhiteSpace(options.Value.TicketKey) ? RandomNumberGenerator.GetBytes(32) : Encoding.UTF8.GetBytes(options.Value.TicketKey);
    }

    public int LifetimeSeconds => _lifetime;

    private sealed record Payload(Guid A, Guid C, Guid G, long E);

    public string Issue(HubIdentity identity)
    {
        var expires = _clock.GetUtcNow().AddSeconds(_lifetime).ToUnixTimeSeconds();
        var body = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new Payload(identity.AccountId, identity.ClientId, identity.AgencyId, expires)));
        return $"{Version}.{body}.{Base64Url(Sign(body))}";
    }

    public bool TryRead(string? ticket, out HubIdentity identity)
    {
        identity = default!;
        var parts = (ticket ?? string.Empty).Split('.');
        if (parts.Length != 3 || parts[0] != Version)
            return false;
        // Constant-time comparison: the signature is what stops anyone minting their own ticket.
        if (!CryptographicOperations.FixedTimeEquals(Sign(parts[1]), FromBase64Url(parts[2])))
            return false;

        try
        {
            var payload = JsonSerializer.Deserialize<Payload>(FromBase64Url(parts[1]));
            if (payload is null || payload.E < _clock.GetUtcNow().ToUnixTimeSeconds())
                return false;
            identity = new HubIdentity(payload.A, payload.C, payload.G);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private byte[] Sign(string body) => HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes(body));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromBase64Url(string value)
    {
        var s = value.Replace('-', '+').Replace('_', '/');
        s = s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
        try
        {
            return Convert.FromBase64String(s);
        }
        catch (FormatException)
        {
            return [];
        }
    }
}

public static class HubTicketDefaults
{
    public const string Scheme = "HubTicket";
}

/// <summary>Signs a hub connection in from its ticket (SignalR sends it as <c>access_token</c> in the query string, since a WebSocket can't set headers).</summary>
public sealed class HubTicketHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, IHubTickets tickets)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Path.StartsWithSegments("/hubs"))
            return Task.FromResult(AuthenticateResult.NoResult());
        var ticket = Request.Query["access_token"].ToString();
        if (ticket.Length == 0)
            return Task.FromResult(AuthenticateResult.NoResult());
        if (!tickets.TryRead(ticket, out var identity))
            return Task.FromResult(AuthenticateResult.Fail("Invalid or expired ticket."));

        var claims = new[]
        {
            new Claim("sub", identity.AccountId.ToString()),
            new Claim(ClientClaims.Account, identity.AccountId.ToString()),
            new Claim(ClientClaims.Client, identity.ClientId.ToString()),
            new Claim(ClientClaims.Agency, identity.AgencyId.ToString()),
            new Claim(ClientClaims.Kind, ClientClaims.KindClient),
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
    }
}
