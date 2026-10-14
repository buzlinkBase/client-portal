using System.Security.Claims;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Api.Security;

/// <summary>
/// A client user's token only says who they are (AuthApi's account id); which client they belong to, whether they are an admin and
/// what they may do is the portal's own data. After the token's signature, issuer, audience and lifetime are checked, the person is
/// looked up and those facts are put on the principal. The lookup is the check that they are still active and so is their client, so
/// a deactivation or a changed role takes effect on the next request, not when the token runs out.
/// </summary>
public static class ClientPrincipal
{
    private static readonly string[] Owned = [ClientClaims.Agency, ClientClaims.Client, ClientClaims.Admin, ClientClaims.Permission, ClientClaims.Kind];

    public static async Task EnrichAsync(TokenValidatedContext context)
    {
        if (context.Principal?.Identity is not ClaimsIdentity identity
            || !Guid.TryParse(identity.FindFirst("sub")?.Value, out var accountId))
        {
            context.Fail("Unauthorized.");
            return;
        }

        var ct = context.HttpContext.RequestAborted;
        var db = context.HttpContext.RequestServices.GetRequiredService<IPortalDb>();
        var found = await (from u in db.Users.AsNoTracking()
                           join c in db.Clients.AsNoTracking() on u.ClientId equals c.Id
                           where u.AuthUserId == accountId
                           select new { User = u, ClientActive = c.IsActive }).FirstOrDefaultAsync(ct);
        if (found is null || !found.User.IsActive || !found.ClientActive)
        {
            context.Fail("Unauthorized.");
            return;
        }

        // Nothing the token carried may pose as one of the portal's own claims.
        foreach (var claim in identity.Claims.Where(c => Owned.Contains(c.Type)).ToList())
            identity.RemoveClaim(claim);

        var permissions = await context.HttpContext.RequestServices.GetRequiredService<IPermissionResolver>().EffectiveAsync(found.User, ct);

        // From here the rest of the code sees the portal's own id for the person, as it always has.
        foreach (var claim in identity.Claims.Where(c => c.Type is "sub" or "name").ToList())
            identity.RemoveClaim(claim);
        identity.AddClaim(new Claim("sub", found.User.Id.ToString()));
        identity.AddClaim(new Claim("name", found.User.FullName));
        identity.AddClaim(new Claim(ClientClaims.Kind, ClientClaims.KindClient));
        identity.AddClaim(new Claim(ClientClaims.Agency, found.User.AgencyId.ToString()));
        identity.AddClaim(new Claim(ClientClaims.Client, found.User.ClientId.ToString()));
        if (found.User.IsClientAdmin)
            identity.AddClaim(new Claim(ClientClaims.Admin, "true"));
        foreach (var permission in permissions)
            identity.AddClaim(new Claim(ClientClaims.Permission, permission));
    }
}
