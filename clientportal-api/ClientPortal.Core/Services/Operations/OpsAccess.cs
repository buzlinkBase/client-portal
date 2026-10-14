using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Services.Billing;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services.Operations;

/// <summary>Who may see what, shared by the vault, ratings and manpower features.</summary>
public static class OpsAccess
{
    /// <summary>A client user holding the permission, in a company whose section is switched on. Agency staff never pass.</summary>
    public static async Task RequireClientAsync(IPortalDb db, Actor actor, string permission, PortalModule module, CancellationToken ct)
    {
        if (actor.IsAgency || actor.ClientId is null)
            throw new PortalException("Forbidden.", 403);
        ClientScope.Require(actor, permission);
        if (!await db.ModuleSwitches.AnyAsync(m => m.ClientId == actor.ClientId && m.Module == module && m.Enabled, ct))
            throw new PortalException("This section is not enabled for your company.", 403);
    }

    /// <summary>The sites a client user may deal with: all of the company's for an admin, otherwise the ones assigned to them.</summary>
    public static async Task<List<Guid>> SiteIdsAsync(IPortalDb db, Actor actor, CancellationToken ct)
    {
        if (actor.IsClientAdmin)
            return await db.Sites.Where(s => s.ClientId == actor.ClientId && s.IsActive).Select(s => s.Id).ToListAsync(ct);
        return await db.UserSites.Where(a => a.UserId == actor.UserId).Select(a => a.SiteId).ToListAsync(ct);
    }

    /// <summary>
    /// The guards a client user may see: every guard of the company for an admin; otherwise the guards who worked at one of the user's
    /// sites in the last six months, which is what "guards assigned to your sites" means once deployments move around.
    /// </summary>
    public static async Task<HashSet<Guid>> GuardIdsAsync(IPortalDb db, Actor actor, DateOnly today, CancellationToken ct)
    {
        if (actor.IsClientAdmin)
            return (await db.Guards.Where(g => g.ClientId == actor.ClientId).Select(g => g.Id).ToListAsync(ct)).ToHashSet();

        var sites = await SiteIdsAsync(db, actor, ct);
        var since = today.AddDays(-180);
        return (await db.DtrRecords.Where(r => r.ClientId == actor.ClientId && sites.Contains(r.SiteId) && r.WorkDate >= since).Select(r => r.GuardId).Distinct().ToListAsync(ct)).ToHashSet();
    }
}
