using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services;

public interface IClientRoleService
{
    Task<IReadOnlyList<RoleDto>> ListAsync(Actor actor, Guid? clientId, CancellationToken ct = default);
    Task<IReadOnlyList<PermissionInfo>> CatalogAsync(Actor actor, Guid? clientId, CancellationToken ct = default);
    Task<RoleDto> CreateAsync(Actor actor, Guid? clientId, RoleRequest request, CancellationToken ct = default);
    Task<RoleDto> UpdateAsync(Actor actor, Guid roleId, RoleRequest request, CancellationToken ct = default);
    Task DeleteAsync(Actor actor, Guid roleId, CancellationToken ct = default);
}

public sealed class ClientRoleService(IPortalDb db, IPermissionResolver resolver, IActivityRecorder activity, TimeProvider clock) : IClientRoleService
{
    private readonly GrantGuard _guard = GrantGuard.Default();

    public async Task<IReadOnlyList<RoleDto>> ListAsync(Actor actor, Guid? clientId, CancellationToken ct = default)
    {
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        if (!actor.Has(Permissions.UsersAssignRoles) && !actor.Has(Permissions.RolesManage) && !actor.Has(Permissions.UsersInvite))
            throw new PortalException("Forbidden.", 403);

        var roles = await db.Roles.Where(r => r.ClientId == client.Id).Include(r => r.Permissions).OrderBy(r => r.Name).ToListAsync(ct);
        return roles.Select(Map).ToList();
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
        if (await db.Roles.AnyAsync(r => r.ClientId == client.Id && r.Name == name, ct))
            throw new PortalException("A role with this name already exists.", 409);

        await EnsureGrantableAsync(actor, client.Id, request.Permissions, ct);

        var now = clock.GetUtcNow().UtcDateTime;
        var role = new ClientRole
        {
            AgencyId = client.AgencyId,
            ClientId = client.Id,
            Name = name,
            Description = request.Description?.Trim(),
            CreatedAt = now,
            UpdatedAt = now,
        };
        SetPermissions(role, request.Permissions, now);
        db.Roles.Add(role);
        activity.Record(client.AgencyId, client.Id, actor.UserId, "role.created", "role", name);
        await db.SaveChangesAsync(ct);
        return Map(role);
    }

    public async Task<RoleDto> UpdateAsync(Actor actor, Guid roleId, RoleRequest request, CancellationToken ct = default)
    {
        ClientScope.Require(actor, Permissions.RolesManage);
        var role = await LoadAsync(actor, roleId, ct);
        if (role.IsBuiltIn)
            throw new PortalException("Built-in roles cannot be edited; create a custom role instead.", 409);

        var name = ValidateName(request);
        if (await db.Roles.AnyAsync(r => r.ClientId == role.ClientId && r.Name == name && r.Id != role.Id, ct))
            throw new PortalException("A role with this name already exists.", 409);
        await EnsureGrantableAsync(actor, role.ClientId, request.Permissions, ct);

        var now = clock.GetUtcNow().UtcDateTime;
        db.RolePermissions.RemoveRange(role.Permissions);
        role.Permissions = [];
        role.Name = name;
        role.Description = request.Description?.Trim();
        role.UpdatedAt = now;
        SetPermissions(role, request.Permissions, now);
        activity.Record(role.AgencyId, role.ClientId, actor.UserId, "role.updated", "role", name);
        await db.SaveChangesAsync(ct);
        return Map(role);
    }

    public async Task DeleteAsync(Actor actor, Guid roleId, CancellationToken ct = default)
    {
        ClientScope.Require(actor, Permissions.RolesManage);
        var role = await LoadAsync(actor, roleId, ct);
        if (role.IsBuiltIn)
            throw new PortalException("Built-in roles cannot be deleted.", 409);
        if (await db.UserRoles.AnyAsync(r => r.RoleId == role.Id, ct))
            throw new PortalException("This role is still assigned to users.", 409);

        db.RolePermissions.RemoveRange(role.Permissions);
        db.Roles.Remove(role);
        activity.Record(role.AgencyId, role.ClientId, actor.UserId, "role.deleted", "role", role.Name);
        await db.SaveChangesAsync(ct);
    }

    private async Task<ClientRole> LoadAsync(Actor actor, Guid roleId, CancellationToken ct)
    {
        var role = await db.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Id == roleId && r.AgencyId == actor.AgencyId, ct)
                   ?? throw new PortalException("Role not found.", 404);
        if (!actor.IsAgency && role.ClientId != actor.ClientId)
            throw new PortalException("Role not found.", 404);
        return role;
    }

    private async Task EnsureGrantableAsync(Actor actor, Guid clientId, IReadOnlyList<string> permissions, CancellationToken ct)
    {
        var enabled = await resolver.EnabledModulesAsync(clientId, ct);
        _guard.Ensure(new GrantContext(actor, clientId, enabled, permissions));
    }

    private static string ValidateName(RoleRequest request)
    {
        var name = (request.Name ?? string.Empty).Trim();
        if (name.Length is < 2 or > 80)
            throw new PortalException("Role name must be 2-80 characters.");
        return name;
    }

    // Added through the set as well as the navigation: on an already-tracked role, a new child with a preset key would
    // otherwise be treated as existing and SaveChanges would fail.
    private void SetPermissions(ClientRole role, IEnumerable<string> permissions, DateTime now)
    {
        foreach (var key in permissions.Distinct())
        {
            var child = new ClientRolePermission { AgencyId = role.AgencyId, RoleId = role.Id, Permission = key, CreatedAt = now, UpdatedAt = now };
            db.RolePermissions.Add(child); // relationship fix-up also lists it in role.Permissions
        }
    }

    private static RoleDto Map(ClientRole r) =>
        new(r.Id, r.Name, r.Description, r.IsBuiltIn, r.Permissions.Select(p => p.Permission).OrderBy(p => p).ToList());
}
