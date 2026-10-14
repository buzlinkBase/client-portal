using Microsoft.IdentityModel.Tokens;

namespace ClientPortal.Api.Security;

/// <summary>Where the keys that validate AuthApi-issued tokens (agency staff and client users alike) come from. Replaceable in tests.</summary>
public interface ISigningKeyResolver
{
    IEnumerable<SecurityKey> Resolve(string? kid);
}

/// <summary>Fetches and caches the HRIS AuthApi signing keys (JWKS) used to validate agency-staff and client-user tokens.</summary>
public sealed class JwksKeyProvider(IHttpClientFactory factory, IConfiguration config, ILogger<JwksKeyProvider> logger) : ISigningKeyResolver
{
    private static readonly TimeSpan Ttl = TimeSpan.FromHours(1);
    private static readonly TimeSpan Backoff = TimeSpan.FromSeconds(30);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IList<SecurityKey> _keys = [];
    private DateTime _fetchedAt = DateTime.MinValue;
    private DateTime _failedAt = DateTime.MinValue;

    public IEnumerable<SecurityKey> Resolve(string? kid)
    {
        EnsureFresh(forceIfMissingKid: kid);
        return kid is null ? _keys : _keys.Where(k => k.KeyId == kid);
    }

    private void EnsureFresh(string? forceIfMissingKid)
    {
        var now = DateTime.UtcNow;
        var stale = now - _fetchedAt > Ttl;
        var missing = forceIfMissingKid is not null && _keys.All(k => k.KeyId != forceIfMissingKid);
        if (!(stale || missing) || now - _failedAt < Backoff)
            return;

        _gate.Wait();
        try
        {
            if (!(DateTime.UtcNow - _fetchedAt > Ttl || (forceIfMissingKid is not null && _keys.All(k => k.KeyId != forceIfMissingKid))))
                return;
            var url = (config["AgencyAuth:AuthServiceUrl"] ?? string.Empty).TrimEnd('/') + "/.well-known/jwks.json";
            var json = factory.CreateClient().GetStringAsync(url).GetAwaiter().GetResult();
            _keys = new JsonWebKeySet(json).GetSigningKeys();
            _fetchedAt = DateTime.UtcNow;
        }
        catch (Exception ex)
        {
            _failedAt = DateTime.UtcNow;
            logger.LogWarning(ex, "Could not refresh JWKS keys");
        }
        finally
        {
            _gate.Release();
        }
    }
}
