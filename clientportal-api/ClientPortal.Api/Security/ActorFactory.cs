using System.Security.Claims;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Security;

namespace ClientPortal.Api.Security;

public interface IActorAccessor
{
    /// <summary>The caller for client, user, role and DTR administration. Agency staff need the Client Manage permission (or the Owner role).</summary>
    Actor Current { get; }

    /// <summary>The caller for billing. Agency staff need at least one billing permission (or the Owner role); each billing action checks its own.</summary>
    Actor Billing { get; }
}

/// <summary>
/// Builds the <see cref="Actor"/> from the authenticated principal. A client user is told apart by the marker the portal itself adds after
/// finding them (see <see cref="ClientPrincipal"/>), never by claims a token brought along.
/// </summary>
public sealed class ActorAccessor(IHttpContextAccessor http) : IActorAccessor
{
    private Actor? _current;
    private Actor? _billing;

    public Actor Current => _current ??= Build(billing: false);

    public Actor Billing => _billing ??= Build(billing: true);

    private Actor Build(bool billing)
    {
        var user = http.HttpContext?.User ?? throw new PortalException("Unauthorized.", 401);

        if (user.FindFirstValue(ClientClaims.Kind) == ClientClaims.KindClient)
        {
            var agency = Guid.TryParse(user.FindFirstValue(ClientClaims.Agency), out var a) ? a : throw new PortalException("Unauthorized.", 401);
            var client = Guid.TryParse(user.FindFirstValue(ClientClaims.Client), out var c) ? c : throw new PortalException("Unauthorized.", 401);
            var id = Guid.TryParse(user.FindFirstValue("sub"), out var u) ? u : throw new PortalException("Unauthorized.", 401);
            var perms = user.FindAll(ClientClaims.Permission).Select(p => p.Value).ToHashSet();
            var account = Guid.TryParse(user.FindFirstValue(ClientClaims.Account), out var acct) ? acct : throw new PortalException("Unauthorized.", 401);
            return new Actor(a, client, id, user.FindFirstValue("name") ?? string.Empty, false, user.FindFirstValue(ClientClaims.Admin) == "true", perms, null, account);
        }

        // Agency staff (HRIS token): tenant == agency.
        var tenant = user.FindFirstValue("tenantId") ?? user.FindFirstValue("tenantid");
        if (!Guid.TryParse(tenant, out var agencyId))
            throw new PortalException("Unauthorized.", 401);

        var isOwner = user.FindAll(ClaimTypes.Role).Concat(user.FindAll("role")).Any(r => r.Value is "Owner");
        var held = isOwner
            ? AgencyPermissions.All.ToHashSet()
            : user.FindAll("permission").Select(p => p.Value).Where(p => AgencyPermissions.All.Contains(p)).ToHashSet();

        var allowed = billing ? held.Any(p => p != AgencyPermissions.ManageClients) : held.Contains(AgencyPermissions.ManageClients);
        if (!allowed)
            throw new PortalException("Forbidden.", 403);

        Guid? userId = Guid.TryParse(user.FindFirstValue("sub"), out var s) ? s : null;
        return new Actor(agencyId, null, userId, user.FindFirstValue("email") ?? "agency", true, false, new HashSet<string>(), held, userId);
    }
}
