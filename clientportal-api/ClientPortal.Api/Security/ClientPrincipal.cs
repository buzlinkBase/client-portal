using System.Security.Claims;
using ClientPortal.Core.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace ClientPortal.Api.Security;

/// <summary>
/// A client user's token only says who they are (AuthApi's account id); which client they are working in, whether they are an admin and what
/// they may do is Tenant Service's answer (see <see cref="IClientAccessResolver"/>). After the token's signature, issuer, audience and lifetime
/// are checked, the person is looked up and those facts are put on the principal. The lookup is the check that they still belong and so does
/// their client, so a deactivation or a changed role takes effect within moments, not when the token runs out.
///
/// Someone who belongs to several clients says which one a request is for in <see cref="ClientHeader"/>; with one membership it is that one.
/// </summary>
public static class ClientPrincipal
{
    /// <summary>The client a request is for, for someone who belongs to more than one.</summary>
    public const string ClientHeader = "X-Client-Id";

    private static readonly string[] Owned =
        [ClientClaims.Agency, ClientClaims.Client, ClientClaims.Admin, ClientClaims.Permission, ClientClaims.Kind, ClientClaims.Account];

    public static async Task EnrichAsync(TokenValidatedContext context)
    {
        if (context.Principal?.Identity is not ClaimsIdentity identity
            || !Guid.TryParse(identity.FindFirst("sub")?.Value, out var accountId))
        {
            context.Fail("Unauthorized.");
            return;
        }

        Guid? requested = null;
        var header = context.HttpContext.Request.Headers[ClientHeader].ToString();
        if (header.Length > 0)
        {
            if (!Guid.TryParse(header, out var parsed))
            {
                context.Fail("Unauthorized.");
                return;
            }
            requested = parsed;
        }

        var ct = context.HttpContext.RequestAborted;
        var resolver = context.HttpContext.RequestServices.GetRequiredService<IClientAccessResolver>();
        // Tenant Service being unreachable is not "unauthorized": the exception is left to the error handler (503), so people are not signed out by an outage.
        var found = await resolver.ResolveAsync(accountId, requested, identity.FindFirst("email")?.Value, identity.FindFirst("name")?.Value, ct);
        if (found is null)
        {
            context.Fail("Unauthorized.");
            return;
        }

        // Nothing the token carried may pose as one of the portal's own claims.
        foreach (var claim in identity.Claims.Where(c => Owned.Contains(c.Type)).ToList())
            identity.RemoveClaim(claim);

        // From here the rest of the code sees the portal's own id for the person, as it always has.
        foreach (var claim in identity.Claims.Where(c => c.Type is "sub" or "name").ToList())
            identity.RemoveClaim(claim);
        identity.AddClaim(new Claim("sub", found.User.Id.ToString()));
        identity.AddClaim(new Claim("name", found.User.FullName));
        identity.AddClaim(new Claim(ClientClaims.Account, accountId.ToString()));
        identity.AddClaim(new Claim(ClientClaims.Kind, ClientClaims.KindClient));
        identity.AddClaim(new Claim(ClientClaims.Agency, found.User.AgencyId.ToString()));
        identity.AddClaim(new Claim(ClientClaims.Client, found.Client.Id.ToString()));
        if (found.IsClientAdmin)
            identity.AddClaim(new Claim(ClientClaims.Admin, "true"));
        foreach (var permission in found.Permissions)
            identity.AddClaim(new Claim(ClientClaims.Permission, permission));
    }
}
