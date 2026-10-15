using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services;

public interface IAgencyClientService
{
    Task<IReadOnlyList<ClientDto>> ListAsync(Actor actor, CancellationToken ct = default);
    Task<ClientDto> CreateAsync(Actor actor, CreateClientRequest request, CancellationToken ct = default);
    Task<ClientDto> SetActiveAsync(Actor actor, Guid clientId, bool active, CancellationToken ct = default);
    Task<IReadOnlyDictionary<PortalModule, bool>> GetModulesAsync(Actor actor, Guid clientId, CancellationToken ct = default);
    Task<IReadOnlyDictionary<PortalModule, bool>> SetModulesAsync(Actor actor, Guid clientId, SetModulesRequest request, CancellationToken ct = default);
    Task<SiteDto> AddSiteAsync(Actor actor, Guid clientId, SiteRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<SiteDto>> ListSitesAsync(Actor actor, Guid? clientId, CancellationToken ct = default);
}

/// <summary>Agency-side administration of client companies: creation, module switches and sites.</summary>
public sealed class AgencyClientService(
    IPortalDb db, ITenantAccess tenant, IInvitations invitations, ClientAccessCache cache, IActivityRecorder activity, TimeProvider clock) : IAgencyClientService
{
    public async Task<IReadOnlyList<ClientDto>> ListAsync(Actor actor, CancellationToken ct = default)
    {
        RequireAgency(actor);
        return await db.Clients.Where(c => c.AgencyId == actor.AgencyId).OrderBy(c => c.Name)
            .Select(c => new ClientDto(c.Id, c.Code, c.Name, c.ExternalId, c.IsActive)).ToListAsync(ct);
    }

    public async Task<ClientDto> CreateAsync(Actor actor, CreateClientRequest request, CancellationToken ct = default)
    {
        RequireAgency(actor);
        var code = (request.Code ?? string.Empty).Trim().ToUpperInvariant();
        var name = (request.Name ?? string.Empty).Trim();
        var adminEmail = (request.AdminEmail ?? string.Empty).Trim().ToLowerInvariant();
        if (code.Length == 0 || name.Length == 0 || !adminEmail.Contains('@') || string.IsNullOrWhiteSpace(request.AdminName))
            throw new PortalException("Code, name and the first admin's name and email are required.");
        if (await db.Clients.AnyAsync(c => c.AgencyId == actor.AgencyId && c.Code == code, ct))
            throw new PortalException("A client with this code already exists.", 409);

        var now = clock.GetUtcNow().UtcDateTime;
        var client = new Client { AgencyId = actor.AgencyId, Code = code, Name = name, ExternalId = request.ExternalId, CreatedAt = now, UpdatedAt = now };
        db.Clients.Add(client);

        ClientProvisioner.Seed(db, client, request.EnabledModules, now);
        activity.Record(actor.AgencyId, client.Id, actor.UserId, "client.created", "client", $"{code} {name}");
        await db.SaveChangesAsync(ct);

        // The client must be known to Tenant Service before anyone can be given a role in it. The built-in roles (Client Admin among them)
        // are Tenant Service's, the same for every client.
        await tenant.UpsertClientAsync(client.AgencyId, client.Id, client.ExternalId, client.Name, client.IsActive, ct);
        try
        {
            var adminRole = (await tenant.ListRolesAsync(actor.Account, client.Id, ct))
                .FirstOrDefault(r => r.IsSystemRole && r.Name == TenantRoleNames.ClientAdmin)
                ?? throw new PortalException("The Client Admin role is not available right now.", 503);
            await invitations.InviteAsync(actor.Account, client.Id, adminEmail, request.AdminName.Trim(), [adminRole.Id], ct);
        }
        catch (PortalException ex)
        {
            throw new PortalException($"The client was created, but its first admin could not be invited: {ex.Message} Send the invitation again from the client's users.", ex.Status);
        }

        // The invited admin's row waits for them, so the user list shows who has been invited.
        db.Users.Add(new ClientUser
        {
            AgencyId = actor.AgencyId, ClientId = client.Id, Email = adminEmail, FullName = request.AdminName.Trim(),
            InvitedBy = actor.Name, CreatedAt = now, UpdatedAt = now,
        });
        await db.SaveChangesAsync(ct);
        return new ClientDto(client.Id, client.Code, client.Name, client.ExternalId, client.IsActive);
    }

    /// <summary>Clients created by ingestion start inactive; the agency activates them once they are ready to log in.</summary>
    public async Task<ClientDto> SetActiveAsync(Actor actor, Guid clientId, bool active, CancellationToken ct = default)
    {
        RequireAgency(actor);
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        client.IsActive = active;
        client.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        activity.Record(client.AgencyId, client.Id, actor.UserId, active ? "client.activated" : "client.deactivated", "client", client.Code);
        await db.SaveChangesAsync(ct);

        // Tenant Service switches the client's people off with it, and a client that came from ingestion is introduced to it here at the latest.
        await tenant.UpsertClientAsync(client.AgencyId, client.Id, client.ExternalId, client.Name, active, ct);
        cache.InvalidateClient(client.Id);
        return new ClientDto(client.Id, client.Code, client.Name, client.ExternalId, client.IsActive);
    }

    public async Task<IReadOnlyDictionary<PortalModule, bool>> GetModulesAsync(Actor actor, Guid clientId, CancellationToken ct = default)
    {
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        var rows = await db.ModuleSwitches.Where(m => m.ClientId == client.Id).ToListAsync(ct);
        return Enum.GetValues<PortalModule>().ToDictionary(m => m, m => m == PortalModule.Access || rows.Any(r => r.Module == m && r.Enabled));
    }

    public async Task<IReadOnlyDictionary<PortalModule, bool>> SetModulesAsync(Actor actor, Guid clientId, SetModulesRequest request, CancellationToken ct = default)
    {
        RequireAgency(actor);
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        var rows = await db.ModuleSwitches.Where(m => m.ClientId == client.Id).ToListAsync(ct);
        var now = clock.GetUtcNow().UtcDateTime;

        foreach (var (module, enabled) in request.Modules)
        {
            if (module == PortalModule.Access)
                continue;
            var row = rows.FirstOrDefault(r => r.Module == module);
            if (row is null)
                db.ModuleSwitches.Add(new ModuleSwitch { AgencyId = client.AgencyId, ClientId = client.Id, Module = module, Enabled = enabled, CreatedAt = now, UpdatedAt = now });
            else
            {
                row.Enabled = enabled;
                row.UpdatedAt = now;
            }
        }

        activity.Record(client.AgencyId, client.Id, actor.UserId, "client.modules-changed", "client", string.Join(",", request.Modules.Select(m => $"{m.Key}={m.Value}")));
        await db.SaveChangesAsync(ct);
        return await GetModulesAsync(actor, clientId, ct);
    }

    public async Task<SiteDto> AddSiteAsync(Actor actor, Guid clientId, SiteRequest request, CancellationToken ct = default)
    {
        RequireAgency(actor);
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        var code = (request.Code ?? string.Empty).Trim().ToUpperInvariant();
        var name = (request.Name ?? string.Empty).Trim();
        if (code.Length == 0 || name.Length == 0)
            throw new PortalException("Site code and name are required.");
        if (await db.Sites.AnyAsync(s => s.ClientId == client.Id && s.Code == code, ct))
            throw new PortalException("A site with this code already exists.", 409);

        var now = clock.GetUtcNow().UtcDateTime;
        var site = new Site { AgencyId = client.AgencyId, ClientId = client.Id, Code = code, Name = name, ExternalId = request.ExternalId, CreatedAt = now, UpdatedAt = now };
        db.Sites.Add(site);
        await db.SaveChangesAsync(ct);
        return new SiteDto(site.Id, site.Code, site.Name, site.IsActive);
    }

    public async Task<IReadOnlyList<SiteDto>> ListSitesAsync(Actor actor, Guid? clientId, CancellationToken ct = default)
    {
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        var query = db.Sites.Where(s => s.ClientId == client.Id);

        // Non-admin client users only ever see the sites they were assigned to.
        if (!actor.IsAgency && !actor.IsClientAdmin)
        {
            var mine = db.UserSites.Where(a => a.UserId == actor.UserId).Select(a => a.SiteId);
            query = query.Where(s => mine.Contains(s.Id));
        }

        return await query.OrderBy(s => s.Name).Select(s => new SiteDto(s.Id, s.Code, s.Name, s.IsActive)).ToListAsync(ct);
    }

    private static void RequireAgency(Actor actor)
    {
        if (!actor.IsAgency)
            throw new PortalException("Agency access required.", 403);
    }
}
