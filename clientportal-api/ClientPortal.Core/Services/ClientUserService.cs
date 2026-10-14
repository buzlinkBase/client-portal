using System.Net;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClientPortal.Core.Services;

public static class ClientScope
{
    /// <summary>Client users are pinned to their own client; agency staff must name one that belongs to their agency.</summary>
    public static async Task<Client> ResolveAsync(IPortalDb db, Actor actor, Guid? requested, CancellationToken ct)
    {
        Guid clientId;
        if (actor.IsAgency)
            clientId = requested ?? throw new PortalException("A client must be specified.");
        else
        {
            clientId = actor.ClientId ?? throw new PortalException("Forbidden.", 403);
            if (requested is not null && requested != clientId)
                throw new PortalException("Forbidden.", 403);
        }

        return await db.Clients.FirstOrDefaultAsync(c => c.Id == clientId && c.AgencyId == actor.AgencyId, ct)
               ?? throw new PortalException("Client not found.", 404);
    }

    public static void Require(Actor actor, string permission)
    {
        if (!actor.Has(permission))
            throw new PortalException($"Missing permission '{permission}'.", 403);
    }
}

/// <summary>Creates and emails single-use invite / password-reset links.</summary>
public interface IInviteIssuer
{
    Task IssueAsync(ClientUser user, string? invitedBy, bool isReset, CancellationToken ct = default);
}

public sealed class InviteIssuer(IPortalDb db, IEmailSender email, IOptions<PortalSettings> options, TimeProvider clock) : IInviteIssuer
{
    private readonly PortalSettings _s = options.Value;

    public async Task IssueAsync(ClientUser user, string? invitedBy, bool isReset, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var pending = await db.Invites.Where(i => i.UserId == user.Id && i.AcceptedAt == null && i.RevokedAt == null).ToListAsync(ct);
        foreach (var old in pending)
            old.RevokedAt = now;

        var token = TokenHasher.NewToken();
        db.Invites.Add(new ClientUserInvite
        {
            AgencyId = user.AgencyId,
            ClientId = user.ClientId,
            UserId = user.Id,
            TokenHash = TokenHasher.Hash(token),
            ExpiresAt = now.AddDays(_s.InviteExpiryDays),
            InvitedBy = invitedBy,
            CreatedAt = now,
            UpdatedAt = now,
        });
        await db.SaveChangesAsync(ct);

        var link = $"{_s.PortalBaseUrl.TrimEnd('/')}/accept-invite?token={token}";
        var name = WebUtility.HtmlEncode(user.FullName);
        var (subject, intro) = isReset
            ? ("Reset your client portal password", "A password reset was requested for your client portal account.")
            : ("You have been invited to the client portal", "You have been invited to the client portal.");
        await email.SendAsync(user.Email, subject,
            $"<p>Hello {name},</p><p>{intro} Use the link below to set your password. It expires in {_s.InviteExpiryDays} days and works once.</p><p><a href=\"{link}\">Set your password</a></p>", ct);
    }
}

public interface IClientUserService
{
    Task<IReadOnlyList<UserDto>> ListAsync(Actor actor, Guid? clientId, CancellationToken ct = default);
    Task<UserDto> InviteAsync(Actor actor, Guid? clientId, InviteUserRequest request, CancellationToken ct = default);
    Task ResendInviteAsync(Actor actor, Guid userId, CancellationToken ct = default);
    Task RevokeInviteAsync(Actor actor, Guid userId, CancellationToken ct = default);
    Task<UserDto> AssignRolesAsync(Actor actor, Guid userId, AssignRolesRequest request, CancellationToken ct = default);
    Task<UserDto> AssignSitesAsync(Actor actor, Guid userId, AssignSitesRequest request, CancellationToken ct = default);
    Task<UserDto> SetActiveAsync(Actor actor, Guid userId, bool active, CancellationToken ct = default);
    Task<UserDto> SetClientAdminAsync(Actor actor, Guid userId, bool isAdmin, CancellationToken ct = default);
    Task ResetAccessAsync(Actor actor, Guid userId, CancellationToken ct = default);
}

public sealed class ClientUserService(
    IPortalDb db,
    IPermissionResolver resolver,
    IInviteIssuer invites,
    IIdentityProvider identity,
    IActivityRecorder activity,
    TimeProvider clock) : IClientUserService
{
    private readonly GrantGuard _guard = GrantGuard.Default();

    public async Task<IReadOnlyList<UserDto>> ListAsync(Actor actor, Guid? clientId, CancellationToken ct = default)
    {
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        ClientScope.Require(actor, Permissions.UsersView);
        var users = await db.Users.Where(u => u.ClientId == client.Id).OrderBy(u => u.FullName).ToListAsync(ct);
        return await MapAsync(client.Id, users, ct);
    }

    public async Task<UserDto> InviteAsync(Actor actor, Guid? clientId, InviteUserRequest request, CancellationToken ct = default)
    {
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        ClientScope.Require(actor, Permissions.UsersInvite);

        var email = (request.Email ?? string.Empty).Trim().ToLowerInvariant();
        if (!email.Contains('@') || string.IsNullOrWhiteSpace(request.FullName))
            throw new PortalException("A name and a valid email are required.");
        if (await db.Users.AnyAsync(u => u.Email == email, ct))
            throw new PortalException("A user with this email already exists.", 409);

        var roleIds = request.RoleIds ?? [];
        var siteIds = request.SiteIds ?? [];
        if (roleIds.Count > 0)
            ClientScope.Require(actor, Permissions.UsersAssignRoles);
        if (request.MakeClientAdmin && !(actor.IsAgency || actor.IsClientAdmin))
            throw new PortalException("Only a Client Admin can create another Client Admin.", 403);

        await EnsureRolesGrantableAsync(actor, client.Id, roleIds, ct);
        await EnsureSitesBelongAsync(client.Id, siteIds, ct);

        var now = clock.GetUtcNow().UtcDateTime;
        var user = new ClientUser
        {
            AgencyId = client.AgencyId,
            ClientId = client.Id,
            Email = email,
            FullName = request.FullName.Trim(),
            IsClientAdmin = request.MakeClientAdmin,
            InvitedBy = actor.Name,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Users.Add(user);
        AddRoles(user, roleIds, now);
        AddSites(user, siteIds, now);
        activity.Record(client.AgencyId, client.Id, actor.UserId, "user.invited", "user", $"{email} roles={roleIds.Count} sites={siteIds.Count} admin={request.MakeClientAdmin}");
        await db.SaveChangesAsync(ct);

        await invites.IssueAsync(user, actor.Name, isReset: false, ct);
        return (await MapAsync(client.Id, [user], ct))[0];
    }

    public async Task ResendInviteAsync(Actor actor, Guid userId, CancellationToken ct = default)
    {
        ClientScope.Require(actor, Permissions.UsersInvite);
        var user = await LoadAsync(actor, userId, ct);
        if (user.AuthUserId is not null)
            throw new PortalException("This user has already accepted the invitation.");
        await invites.IssueAsync(user, actor.Name, isReset: false, ct);
        activity.Record(user.AgencyId, user.ClientId, actor.UserId, "user.invite-resent", "user", user.Email);
        await db.SaveChangesAsync(ct);
    }

    public async Task RevokeInviteAsync(Actor actor, Guid userId, CancellationToken ct = default)
    {
        ClientScope.Require(actor, Permissions.UsersInvite);
        var user = await LoadAsync(actor, userId, ct);
        if (user.AuthUserId is not null)
            throw new PortalException("This user has already accepted the invitation; deactivate the user instead.");

        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var invite in await db.Invites.Where(i => i.UserId == user.Id && i.AcceptedAt == null && i.RevokedAt == null).ToListAsync(ct))
            invite.RevokedAt = now;
        db.UserRoles.RemoveRange(db.UserRoles.Where(r => r.UserId == user.Id));
        db.UserSites.RemoveRange(db.UserSites.Where(s => s.UserId == user.Id));
        db.Users.Remove(user);
        activity.Record(user.AgencyId, user.ClientId, actor.UserId, "user.invite-revoked", "user", user.Email);
        await db.SaveChangesAsync(ct);
    }

    public async Task<UserDto> AssignRolesAsync(Actor actor, Guid userId, AssignRolesRequest request, CancellationToken ct = default)
    {
        ClientScope.Require(actor, Permissions.UsersAssignRoles);
        var user = await LoadAsync(actor, userId, ct);
        if (!actor.IsAgency && actor.UserId == user.Id)
            throw new PortalException("You cannot change your own roles.", 403);

        // Removing a role the actor does not hold is fine, but the roles being applied must all be grantable by the actor.
        await EnsureRolesGrantableAsync(actor, user.ClientId, request.RoleIds, ct);

        var now = clock.GetUtcNow().UtcDateTime;
        db.UserRoles.RemoveRange(db.UserRoles.Where(r => r.UserId == user.Id));
        AddRoles(user, request.RoleIds, now);
        user.UpdatedAt = now;
        activity.Record(user.AgencyId, user.ClientId, actor.UserId, "user.roles-changed", "user", $"{user.Email} roles={request.RoleIds.Count}");
        await db.SaveChangesAsync(ct);
        return (await MapAsync(user.ClientId, [user], ct))[0];
    }

    public async Task<UserDto> AssignSitesAsync(Actor actor, Guid userId, AssignSitesRequest request, CancellationToken ct = default)
    {
        ClientScope.Require(actor, Permissions.UsersAssignRoles);
        var user = await LoadAsync(actor, userId, ct);
        await EnsureSitesBelongAsync(user.ClientId, request.SiteIds, ct);

        var now = clock.GetUtcNow().UtcDateTime;
        db.UserSites.RemoveRange(db.UserSites.Where(s => s.UserId == user.Id));
        AddSites(user, request.SiteIds, now);
        user.UpdatedAt = now;
        activity.Record(user.AgencyId, user.ClientId, actor.UserId, "user.sites-changed", "user", $"{user.Email} sites={request.SiteIds.Count}");
        await db.SaveChangesAsync(ct);
        return (await MapAsync(user.ClientId, [user], ct))[0];
    }

    public async Task<UserDto> SetActiveAsync(Actor actor, Guid userId, bool active, CancellationToken ct = default)
    {
        ClientScope.Require(actor, Permissions.UsersManage);
        var user = await LoadAsync(actor, userId, ct);
        if (!active)
        {
            if (!actor.IsAgency && actor.UserId == user.Id)
                throw new PortalException("You cannot deactivate yourself.", 403);
            await EnsureNotLastAdminAsync(user, ct);
        }

        var now = clock.GetUtcNow().UtcDateTime;
        user.IsActive = active;
        user.UpdatedAt = now;
        activity.Record(user.AgencyId, user.ClientId, actor.UserId, active ? "user.activated" : "user.deactivated", "user", user.Email);
        await db.SaveChangesAsync(ct);
        return (await MapAsync(user.ClientId, [user], ct))[0];
    }

    public async Task<UserDto> SetClientAdminAsync(Actor actor, Guid userId, bool isAdmin, CancellationToken ct = default)
    {
        if (!(actor.IsAgency || actor.IsClientAdmin))
            throw new PortalException("Only a Client Admin can change admin status.", 403);
        var user = await LoadAsync(actor, userId, ct);
        if (!isAdmin)
            await EnsureNotLastAdminAsync(user, ct);

        var now = clock.GetUtcNow().UtcDateTime;
        user.IsClientAdmin = isAdmin;
        user.UpdatedAt = now;
        activity.Record(user.AgencyId, user.ClientId, actor.UserId, isAdmin ? "user.admin-granted" : "user.admin-revoked", "user", user.Email);
        await db.SaveChangesAsync(ct);
        return (await MapAsync(user.ClientId, [user], ct))[0];
    }

    public async Task ResetAccessAsync(Actor actor, Guid userId, CancellationToken ct = default)
    {
        ClientScope.Require(actor, Permissions.UsersManage);
        var user = await LoadAsync(actor, userId, ct);
        activity.Record(user.AgencyId, user.ClientId, actor.UserId, "user.access-reset", "user", user.Email);
        await db.SaveChangesAsync(ct);
        // Someone who has not accepted yet gets a fresh invitation; everyone else gets a reset link from the identity service.
        if (user.AuthUserId is null)
            await invites.IssueAsync(user, actor.Name, isReset: false, ct);
        else
            await identity.ForgotPasswordAsync(user.Email, ct);
    }

    // ---- helpers -------------------------------------------------------------------------------------------------

    private async Task<ClientUser> LoadAsync(Actor actor, Guid userId, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.AgencyId == actor.AgencyId, ct)
                   ?? throw new PortalException("User not found.", 404);
        if (!actor.IsAgency && user.ClientId != actor.ClientId)
            throw new PortalException("User not found.", 404);
        return user;
    }

    private async Task EnsureRolesGrantableAsync(Actor actor, Guid clientId, IReadOnlyCollection<Guid> roleIds, CancellationToken ct)
    {
        if (roleIds.Count == 0)
            return;
        var distinct = roleIds.Distinct().ToList();
        var roles = await db.Roles.Where(r => r.ClientId == clientId && distinct.Contains(r.Id)).Include(r => r.Permissions).ToListAsync(ct);
        if (roles.Count != distinct.Count)
            throw new PortalException("One or more roles do not belong to this client.");

        var enabled = await resolver.EnabledModulesAsync(clientId, ct);
        // Permissions of switched-off modules are inert (the resolver filters them out), so only the live ones count toward the ceiling.
        var permissions = roles.SelectMany(r => r.Permissions.Select(p => p.Permission))
            .Where(p => Permissions.ModuleOf(p) == PortalModule.Access || enabled.Contains(Permissions.ModuleOf(p)))
            .Distinct().ToList();
        _guard.Ensure(new GrantContext(actor, clientId, enabled, permissions));
    }

    private async Task EnsureSitesBelongAsync(Guid clientId, IReadOnlyCollection<Guid> siteIds, CancellationToken ct)
    {
        if (siteIds.Count == 0)
            return;
        var distinct = siteIds.Distinct().ToList();
        var count = await db.Sites.CountAsync(s => s.ClientId == clientId && distinct.Contains(s.Id), ct);
        if (count != distinct.Count)
            throw new PortalException("One or more sites do not belong to this client.");
    }

    private async Task EnsureNotLastAdminAsync(ClientUser user, CancellationToken ct)
    {
        if (!user.IsClientAdmin)
            return;
        var others = await db.Users.CountAsync(u => u.ClientId == user.ClientId && u.IsClientAdmin && u.IsActive && u.Id != user.Id, ct);
        if (others == 0)
            throw new PortalException("A client must keep at least one active Client Admin.", 409);
    }

    private void AddRoles(ClientUser user, IEnumerable<Guid> roleIds, DateTime now)
    {
        foreach (var roleId in roleIds.Distinct())
            db.UserRoles.Add(new ClientUserRole { AgencyId = user.AgencyId, UserId = user.Id, RoleId = roleId, CreatedAt = now, UpdatedAt = now });
    }

    private void AddSites(ClientUser user, IEnumerable<Guid> siteIds, DateTime now)
    {
        foreach (var siteId in siteIds.Distinct())
            db.UserSites.Add(new UserSiteAssignment { AgencyId = user.AgencyId, UserId = user.Id, SiteId = siteId, CreatedAt = now, UpdatedAt = now });
    }

    private async Task<IReadOnlyList<UserDto>> MapAsync(Guid clientId, IReadOnlyList<ClientUser> users, CancellationToken ct)
    {
        var ids = users.Select(u => u.Id).ToList();
        var roles = await db.UserRoles.Where(r => ids.Contains(r.UserId)).ToListAsync(ct);
        var sites = await db.UserSites.Where(s => ids.Contains(s.UserId)).ToListAsync(ct);
        return users.Select(u => new UserDto(
            u.Id, u.Email, u.FullName, u.IsActive, u.IsClientAdmin, u.AuthUserId is null, u.LastLoginAt,
            roles.Where(r => r.UserId == u.Id).Select(r => r.RoleId).ToList(),
            sites.Where(s => s.UserId == u.Id).Select(s => s.SiteId).ToList())).ToList();
    }
}
