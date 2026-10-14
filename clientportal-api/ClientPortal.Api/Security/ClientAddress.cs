using ClientPortal.Core.Abstractions;

namespace ClientPortal.Api.Security;

/// <summary>The caller's address. Forwarded headers are applied only for the configured trusted proxies, so this is the real client, not a claim.</summary>
public sealed class HttpClientAddress(IHttpContextAccessor http) : IClientAddress
{
    public string? Current => http.HttpContext?.Connection.RemoteIpAddress?.ToString();
}
