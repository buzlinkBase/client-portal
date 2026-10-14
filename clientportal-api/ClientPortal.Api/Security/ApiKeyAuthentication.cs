using System.Security.Claims;
using System.Text.Encodings.Web;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Services.Dtr;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace ClientPortal.Api.Security;

public static class ApiKeyDefaults
{
    public const string Scheme = "ApiKey";
    public const string Header = "X-Api-Key";
    public const string AgencyClaim = "agency";
    public const string SourceClaim = "source";
    public const string SourceNameClaim = "source_name";
}

/// <summary>Authenticates integrations by the X-Api-Key header. The resulting principal can only reach the ingestion endpoints.</summary>
public sealed class ApiKeyHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IIntegrationSourceService sources) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(ApiKeyDefaults.Header, out var header))
            return AuthenticateResult.NoResult();

        var ctx = await sources.AuthenticateAsync(header.ToString(), Context.RequestAborted);
        if (ctx is null)
            return AuthenticateResult.Fail("Invalid API key.");

        var identity = new ClaimsIdentity(
        [
            new Claim(ApiKeyDefaults.AgencyClaim, ctx.AgencyId.ToString()),
            new Claim(ApiKeyDefaults.SourceClaim, ctx.SourceId.ToString()),
            new Claim(ApiKeyDefaults.SourceNameClaim, ctx.SourceName),
        ], ApiKeyDefaults.Scheme);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), ApiKeyDefaults.Scheme));
    }
}

public static class IngestContextExtensions
{
    public static IngestContext ToIngestContext(this ClaimsPrincipal user) =>
        new(Guid.Parse(user.FindFirstValue(ApiKeyDefaults.AgencyClaim)!), Guid.Parse(user.FindFirstValue(ApiKeyDefaults.SourceClaim)!), user.FindFirstValue(ApiKeyDefaults.SourceNameClaim)!);
}
