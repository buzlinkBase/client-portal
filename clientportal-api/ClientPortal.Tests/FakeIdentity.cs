using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using ClientPortal.Api.Security;
using ClientPortal.Core.Abstractions;
using Microsoft.IdentityModel.Tokens;

namespace ClientPortal.Tests;

/// <summary>
/// Stands in for AuthApi: accounts, passwords, rotating refresh tokens and reset links, and real RSA-signed tokens that the portal
/// validates through <see cref="ISigningKeyResolver"/> exactly as it would validate AuthApi's.
/// </summary>
public sealed class FakeIdentity : IIdentityProvider, ISigningKeyResolver
{
    public const string Issuer = "Onepunch";
    public const string ClientAudience = "Onepunch.ClientPortal";
    public const string AgencyAudience = "Onepunch.AuthService";
    public const string GoodResetToken = "good-reset-token";

    private readonly Dictionary<string, (Guid Id, string Password)> _accounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (Guid AccountId, bool Revoked)> _refresh = [];

    public FakeIdentity()
    {
        Key = new RsaSecurityKey(RSA.Create(2048)) { KeyId = "test-key" };
    }

    public RsaSecurityKey Key { get; }

    public List<string> ResetRequested { get; } = [];
    public List<(string Email, string Token, string NewPassword)> Resets { get; } = [];

    public IEnumerable<SecurityKey> Resolve(string? kid) => kid is null || kid == Key.KeyId ? [Key] : [];

    /// <summary>An account that exists independently of the portal (for example somebody's HRIS login).</summary>
    public Guid AddAccount(string email, string password)
    {
        var id = Guid.NewGuid();
        _accounts[email] = (id, password);
        return id;
    }

    public Guid? AccountOf(string email) => _accounts.TryGetValue(email, out var a) ? a.Id : null;

    public bool IsLive(string refreshToken) => _refresh.TryGetValue(refreshToken, out var r) && !r.Revoked;

    public int LiveSessions => _refresh.Values.Count(r => !r.Revoked);

    public string Mint(
        Guid accountId, string email, string audience = ClientAudience, string issuer = Issuer, DateTime? expires = null,
        SecurityKey? key = null, IEnumerable<Claim>? extra = null)
    {
        var now = DateTime.UtcNow;
        var claims = new List<Claim> { new("sub", accountId.ToString()), new("email", email), new("name", "From the token") };
        if (extra is not null)
            claims.AddRange(extra);
        var credentials = new SigningCredentials(key ?? Key, SecurityAlgorithms.RsaSha256);
        var jwt = new JwtSecurityToken(issuer, audience, claims, now.AddMinutes(-10), expires ?? now.AddMinutes(10), credentials);
        return new JwtSecurityTokenHandler().WriteToken(jwt);
    }

    public Task<IdentitySession> LoginAsync(string email, string password, CancellationToken ct = default)
    {
        if (!_accounts.TryGetValue(email, out var account) || account.Password != password)
            throw new PortalException("Invalid email or password.", 401);
        return Task.FromResult(NewSession(account.Id, email));
    }

    public Task<IdentitySession> RefreshAsync(string refreshToken, CancellationToken ct = default)
    {
        if (!_refresh.TryGetValue(refreshToken, out var stored) || stored.Revoked)
            throw new PortalException("Session expired. Please sign in again.", 401);
        _refresh[refreshToken] = (stored.AccountId, true);
        var email = _accounts.First(a => a.Value.Id == stored.AccountId).Key;
        return Task.FromResult(NewSession(stored.AccountId, email));
    }

    public Task LogoutAsync(string refreshToken, CancellationToken ct = default)
    {
        if (_refresh.TryGetValue(refreshToken, out var stored))
            _refresh[refreshToken] = (stored.AccountId, true);
        return Task.CompletedTask;
    }

    public Task ForgotPasswordAsync(string email, CancellationToken ct = default)
    {
        ResetRequested.Add(email);
        return Task.CompletedTask;
    }

    public Task ResetPasswordAsync(string email, string token, string newPassword, CancellationToken ct = default)
    {
        Resets.Add((email, token, newPassword));
        if (token != GoodResetToken || !_accounts.TryGetValue(email, out var account))
            throw new PortalException("This reset link is invalid or has expired.", 400);
        _accounts[email] = (account.Id, newPassword);
        foreach (var key in _refresh.Where(r => r.Value.AccountId == account.Id).Select(r => r.Key).ToList())
            _refresh[key] = (account.Id, true);
        return Task.CompletedTask;
    }

    public Task<EnsuredAccount> EnsureAccountAsync(string email, string fullName, string password, CancellationToken ct = default)
    {
        if (_accounts.TryGetValue(email, out var existing))
            return Task.FromResult(new EnsuredAccount(existing.Id, false));
        return Task.FromResult(new EnsuredAccount(AddAccount(email, password), true));
    }

    private IdentitySession NewSession(Guid accountId, string email)
    {
        var refresh = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        _refresh[refresh] = (accountId, false);
        var now = DateTime.UtcNow;
        return new IdentitySession(Mint(accountId, email), now.AddMinutes(15), refresh, now.AddDays(7), accountId, email);
    }
}
