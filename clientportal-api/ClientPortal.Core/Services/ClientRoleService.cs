using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Domain.Entities;

namespace ClientPortal.Core.Services;

public interface IClientRoleService
{
    Task<IReadOnlyList<RoleDto>> ListAsync(Actor actor, Guid? clientId, CancellationToken ct = default);
    Task<IReadOnlyList<PermissionInfo>> CatalogAsync(Actor actor, Guid? clientId, CancellationToken ct = default);
    Task<RoleDto> CreateAsync(Actor actor, Guid? clientId, RoleRequest request, CancellationToken ct = default);
    Task<RoleDto> UpdateAsync(Actor actor, Guid? clientId, Guid roleId, RoleRequest request, CancellationToken ct = default);
    Task DeleteAsync(Actor actor, Guid? clientId, Guid roleId, CancellationToken ct = default);
}

/// <summary>
/// The roles a client's users can hold. They live in Tenant Service (the built-in ones for every client, and the custom ones a client makes
/// for itself); the portal still decides which permissions exist, which are switched off for a client, and that nobody grants one they lack.
/// </summary>
public sealed class ClientRoleService(
    IPortalDb db, IPermissionResolver resolver, ITenantAccess tenant, ClientAccessCache cache, IActivityRecorder activity) : IClientRoleService
{
    private readonly GrantGuard _guard = GrantGuard.Default();

    public async Task<IReadOnlyList<RoleDto>> ListAsync(Actor actor, Guid? clientId, CancellationToken ct = default)
    {
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        if (!actor.Has(Permissions.UsersAssignRoles) && !actor.Has(Permissions.RolesManage) && !actor.Has(Permissions.UsersInvite))
            throw new PortalException("Forbidden.", 403);

        return (await tenant.ListRolesAsync(actor.Account, client.Id, ct)).Select(Map).ToList();
    }

    public async Task<IReadOnlyList<PermissionInfo>> CatalogAsync(Actor actor, Guid? clientId, CancellationToken ct = default)
    {
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        var enabled = await resolver.EnabledModulesAsync(client.Id, ct);
        return Permissions.All
            .Select(p => new PermissionInfo(p.Key, p.Module, p.Description,
                (p.Module == PortalModule.Access || enabled.Contains(p.Module)) && actor.Has(p.Key)))
            .ToList();
    }

    public async Task<RoleDto> CreateAsync(Actor actor, Guid? clientId, RoleRequest request, CancellationToken ct = default)
    {
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        ClientScope.Require(actor, Permissions.RolesManage);
        var name = ValidateName(request);
        await EnsureGrantableAsync(actor, client.Id, request.Permissions, ct);

        var role = await tenant.SaveRoleAsync(actor.Account, client.Id, null, name, request.Description?.Trim(),
            await PermissionIdsAsync(actor, client.Id, request.Permissions, ct), ct);
        activity.Record(client.AgencyId, client.Id, actor.UserId, "role.created", "role", name);
        await db.SaveChangesAsync(ct);
        return Map(role);
    }

    public async Task<RoleDto> UpdateAsync(Actor actor, Guid? clientId, Guid roleId, RoleRequest request, CancellationToken ct = default)
    {
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        ClientScope.Require(actor, Permissions.RolesManage);
        await LoadCustomAsync(actor, client.Id, roleId, ct);

        var name = ValidateName(request);
        await EnsureGrantableAsync(actor, client.Id, request.Permissions, ct);

        var role = await tenant.SaveRoleAsync(actor.Account, client.Id, roleId, name, request.Description?.Trim(),
            await PermissionIdsAsync(actor, client.Id, request.Permissions, ct), ct);
        // Everyone holding the role is affected by what it now grants.
        cache.InvalidateClient(client.Id);
        activity.Record(client.AgencyId, client.Id, actor.UserId, "role.updated", "role", name);
        await db.SaveChangesAsync(ct);
        return Map(role);
    }

    public async Task DeleteAsync(Actor actor, Guid? clientId, Guid roleId, CancellationToken ct = default)
    {
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        ClientScope.Require(actor, Permissions.RolesManage);
        var role = await LoadCustomAsync(actor, client.Id, roleId, ct);

        await tenant.DeleteRoleAsync(actor.Account, client.Id, roleId, ct);
        activity.Record(client.AgencyId, client.Id, actor.UserId, "role.deleted", "role", role.Name);
        await db.SaveChangesAsync(ct);
    }

    // A client's own role: built-in ones are shared by every client and can't be changed.
    private async Task<TenantRole> LoadCustomAsync(Actor actor, Guid clientId, Guid roleId, CancellationToken ct)
    {
        var role = (await tenant.ListRolesAsync(actor.Account, clientId, ct)).FirstOrDefault(r => r.Id == roleId)
                   ?? throw new PortalException("Role not found.", 404);
        if (role.IsSystemRole)
            throw new PortalException("Built-in roles cannot be edited or deleted; create a custom role instead.", 409);
        return role;
    }

    private async Task EnsureGrantableAsync(Actor actor, Guid clientId, IReadOnlyList<string> permissions, CancellationToken ct)
    {
        var enabled = await resolver.EnabledModulesAsync(clientId, ct);
        _guard.Ensure(new GrantContext(actor, clientId, enabled, permissions));
    }

    private async Task<IReadOnlyCollection<Guid>> PermissionIdsAsync(Actor actor, Guid clientId, IEnumerable<string> keys, CancellationToken ct)
    {
        var byCode = (await tenant.ListPermissionsAsync(actor.Account, clientId, ct)).ToDictionary(p => p.Code, p => p.Id);
        return keys.Distinct().Select(key => byCode.TryGetValue(PermissionCodes.ToCode(key), out var id)
            ? id
            : throw new PortalException($"Unknown permission '{key}'.")).ToList();
    }

    private static string ValidateName(RoleRequest request)
    {
        var name = (request.Name ?? string.Empty).Trim();
        if (name.Length is < 2 or > 80)
            throw new PortalException("Role name must be 2-80 characters.");
        return name;
    }

    private static RoleDto Map(TenantRole r) =>
        new(r.Id, r.Name, string.IsNullOrEmpty(r.Description) ? null : r.Description, r.IsSystemRole,
            PermissionCodes.ToKeys(r.Permissions.Select(p => p.Code)).OrderBy(p => p).ToList());
}
