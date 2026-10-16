using System.Collections.Concurrent;
using ClientPortal.Core.Abstractions;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace ClientPortal.Core.Security;

/// <summary>
/// Remembers what Tenant Service said a person may do in a client, for a few seconds, so a page that makes several calls asks once. A change made
/// through this API, or announced by Tenant Service (<c>ClientMembershipChanged</c>), drops the answer at once; the short lifetime is only the
/// backstop for a change made somewhere this process never hears about.
/// </summary>
public sealed class ClientAccessCache(IMemoryCache cache)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(20);

    // Bumping a client's version makes every cached answer for that client unreachable (a role's permissions changed: everyone holding it is affected).
    private readonly ConcurrentDictionary<Guid, int> _versions = new();

    private string Key(Guid accountId, Guid clientId) => $"cpa:{clientId}:{_versions.GetValueOrDefault(clientId)}:{accountId}";

    public bool TryGet(Guid accountId, Guid clientId, out ClientAccessInfo? info) => cache.TryGetValue(Key(accountId, clientId), out info);

    public void Set(Guid accountId, Guid clientId, ClientAccessInfo info) => cache.Set(Key(accountId, clientId), info, Lifetime);

    public void Invalidate(Guid accountId, Guid clientId) => cache.Remove(Key(accountId, clientId));

    public void InvalidateClient(Guid clientId) => _versions.AddOrUpdate(clientId, 1, (_, v) => v + 1);
}

/// <summary>A person's standing in one client, ready for the rest of the portal: their row here, the client, and what they may do now.</summary>
public sealed record ResolvedAccess(ClientUser User, Client Client, ClientAccessInfo Info, IReadOnlySet<string> Permissions)
{
    public bool IsClientAdmin => Info.IsClientAdmin;
}

public interface IClientAccessResolver
{
    /// <summary>
    /// The person's standing in a client, or null when they have none (no membership, switched off, or the client is). With no
    /// <paramref name="requestedClientId"/> it is the one client they belong to; someone in several must say which.
    /// </summary>
    Task<ResolvedAccess?> ResolveAsync(Guid accountId, Guid? requestedClientId, string? email, string? fullName, CancellationToken ct = default);

    /// <summary>The clients the person can sign in to (active in both Tenant Service and here).</summary>
    Task<IReadOnlyList<ClientAccessInfo>> ListClientsAsync(Guid accountId, CancellationToken ct = default);
}

/// <summary>
/// Effective permissions = what the person's roles grant in Tenant Service (everything for a Client Admin), limited to the portal sections the
/// agency switched on for that client. The portal keeps one <see cref="ClientUser"/> row per person per client: their id in the rest of the
/// portal (sites, activity, who signed off what), created the first time Tenant Service says they belong.
/// </summary>
public sealed class ClientAccessResolver(IPortalDb db, ITenantAccess tenant, ClientAccessCache cache, TimeProvider clock) : IClientAccessResolver
{
    public async Task<IReadOnlyList<ClientAccessInfo>> ListClientsAsync(Guid accountId, CancellationToken ct = default)
    {
        var everything = await tenant.ListForAccountAsync(accountId, ct);
        var all = everything.Where(a => a.IsActive).ToList();
        if (all.Count == 0)
        {
            // Nothing usable, and the reason is the agency rather than the person: say so, instead of looking like "no access".
            if (everything.Any(a => a.IsAgencySuspended))
                throw PortalErrorCodes.AgencySuspendedError();
            return [];
        }

        var ids = all.Select(a => a.ClientId).ToList();
        var live = await db.Clients.AsNoTracking().Where(c => ids.Contains(c.Id) && c.IsActive).Select(c => c.Id).ToListAsync(ct);
        foreach (var info in all)
            cache.Set(accountId, info.ClientId, info);
        return all.Where(a => live.Contains(a.ClientId)).OrderBy(a => a.ClientName).ToList();
    }

    public async Task<ResolvedAccess?> ResolveAsync(Guid accountId, Guid? requestedClientId, string? email, string? fullName, CancellationToken ct = default)
    {
        var clientId = requestedClientId;
        if (clientId is null)
        {
            var clients = await ListClientsAsync(accountId, ct);
            if (clients.Count != 1)
                return null;
            clientId = clients[0].ClientId;
        }

        if (!cache.TryGet(accountId, clientId.Value, out var info) || info is null)
        {
            info = await tenant.ResolveAsync(accountId, clientId.Value, ct);
            if (info is null)
                return null;
            cache.Set(accountId, clientId.Value, info);
        }

        if (info.IsAgencySuspended)
            throw PortalErrorCodes.AgencySuspendedError();
        if (!info.IsActive)
            return null;

        var client = await db.Clients.AsNoTracking().FirstOrDefaultAsync(c => c.Id == clientId && c.IsActive, ct);
        if (client is null || client.AgencyId != info.AgencyId)
            return null;

        var enabled = await db.ModuleSwitches.Where(m => m.ClientId == client.Id && m.Enabled).Select(m => m.Module).ToListAsync(ct);
        var available = Permissions.ForModules(enabled.ToHashSet()).ToHashSet();
        var permissions = info.IsClientAdmin
            ? available
            : PermissionCodes.ToKeys(info.Permissions).Where(available.Contains).ToHashSet();

        var user = await EnsureUserAsync(client, accountId, email, fullName, ct);
        return new ResolvedAccess(user, client, info, permissions);
    }

    /// <summary>
    /// The person's row in this client. An invitation leaves one waiting (with the sites they were given) before the person has a login;
    /// it is claimed by email the first time they turn up. Otherwise one is created.
    /// </summary>
    private async Task<ClientUser> EnsureUserAsync(Client client, Guid accountId, string? email, string? fullName, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.ClientId == client.Id && u.AuthUserId == accountId, ct);
        if (user is not null)
            return user;

        var normalized = (email ?? string.Empty).Trim().ToLowerInvariant();
        var now = clock.GetUtcNow().UtcDateTime;
        user = normalized.Length == 0
            ? null
            : await db.Users.FirstOrDefaultAsync(u => u.ClientId == client.Id && u.AuthUserId == null && u.Email == normalized, ct);
        if (user is null)
        {
            user = new ClientUser
            {
                AgencyId = client.AgencyId,
                ClientId = client.Id,
                Email = normalized,
                FullName = string.IsNullOrWhiteSpace(fullName) ? normalized.Split('@')[0] : fullName.Trim(),
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.Users.Add(user);
        }

        user.AuthUserId = accountId;
        user.UpdatedAt = now;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two first requests raced to create the same row; the other one won, so use that.
            db.ResetTracking();
            return await db.Users.FirstAsync(u => u.ClientId == client.Id && u.AuthUserId == accountId, ct);
        }
        return user;
    }
}
