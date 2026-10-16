using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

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

    /// <summary>Takes someone who has accepted out of the client altogether (a pending invitation is revoked instead).</summary>
    Task RemoveAsync(Actor actor, Guid userId, CancellationToken ct = default);
}

/// <summary>
/// A client's users. Who belongs and what roles they hold is Tenant Service's (and the portal asks it for everything); invitations are Auth
/// Service's. What stays here is what is the portal's own: each person's row (their id across the portal's data) and the sites they may see.
/// The rules that protect a client (it keeps a Client Admin, nobody edits themselves, nobody grants what they lack) are enforced where the
/// roles live, so they hold however a change is made.
///
/// A person who has been invited but has not accepted yet is listed from their waiting invitation, and can be re-sent, revoked and given
/// sites, but their roles are the invitation's: to change them, revoke and invite again.
/// </summary>
public sealed class ClientUserService(
    IPortalDb db,
    ITenantAccess tenant,
    IInvitations invitations,
    IIdentityProvider identity,
    ClientAccessCache cache,
    IActivityRecorder activity,
    TimeProvider clock,
    IClientDirectory directory) : IClientUserService
{
    public async Task<IReadOnlyList<UserDto>> ListAsync(Actor actor, Guid? clientId, CancellationToken ct = default)
    {
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        ClientScope.Require(actor, Permissions.UsersView);

        var members = await tenant.ListMembersAsync(actor.Account, client.Id, ct);
        var pending = await invitations.ListPendingAsync(client.Id, ct);
        var admin = pending.Count > 0 ? await AdminRoleIdAsync(actor, client.Id, ct) : Guid.Empty;

        var stubs = await db.Users.Where(u => u.ClientId == client.Id).ToListAsync(ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var rows = new List<(ClientUser User, TenantMember? Member, InviteInfo? Invite)>();
        foreach (var member in members)
            rows.Add((EnsureUser(client, stubs, member.AccountId, member.Email, member.FullName, now), member, null));
        foreach (var invite in pending)
            rows.Add((EnsureUser(client, stubs, null, invite.Email, invite.Name, now), null, invite));
        await db.SaveChangesAsync(ct);

        var dtos = await MapAsync(rows, admin, ct);
        return dtos.OrderBy(u => u.FullName).ToList();
    }

    public async Task<UserDto> InviteAsync(Actor actor, Guid? clientId, InviteUserRequest request, CancellationToken ct = default)
    {
        Client client;
        if (request.HrisClient is { } hris)
        {
            // Agency staff inviting for a client HRIS has and the portal may not: the portal's copy is made (and switched on) first, under HRIS's id.
            if (!actor.IsAgency)
                throw new PortalException("Forbidden.", 403);
            client = await directory.EnsureAsync(actor.AgencyId, hris, activate: true, ct);
        }
        else
            client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        ClientScope.Require(actor, Permissions.UsersInvite);

        var email = (request.Email ?? string.Empty).Trim().ToLowerInvariant();
        if (!email.Contains('@') || string.IsNullOrWhiteSpace(request.FullName))
            throw new PortalException("A name and a valid email are required.");

        var roleIds = (request.RoleIds ?? []).ToList();
        var siteIds = request.SiteIds ?? [];
        if (roleIds.Count > 0)
            ClientScope.Require(actor, Permissions.UsersAssignRoles);
        if (request.MakeClientAdmin && !(actor.IsAgency || actor.IsClientAdmin))
            throw new PortalException("Only a Client Admin can create another Client Admin.", 403);
        if (request.MakeClientAdmin)
            roleIds.Add(await AdminRoleIdAsync(actor, client.Id, ct));
        if (roleIds.Count == 0)
            throw new PortalException("Choose at least one role for the new user.");
        await EnsureSitesBelongAsync(client.Id, siteIds, ct);
        await EnsureMayGiveSitesAsync(actor, siteIds, ct);

        // Auth Service sends it, after Tenant Service has said this person may invite this one with these roles; a refusal leaves nothing behind here.
        var fullName = request.FullName.Trim();
        var invite = await invitations.InviteAsync(actor.Account, client.Id, email, fullName, roleIds.Distinct().ToList(), ct);

        var now = clock.GetUtcNow().UtcDateTime;
        var stubs = await db.Users.Where(u => u.ClientId == client.Id && u.Email == email).ToListAsync(ct);
        var user = EnsureUser(client, stubs, null, email, fullName, now);
        user.FullName = fullName;
        user.InvitedBy = actor.Name;
        db.UserSites.RemoveRange(db.UserSites.Where(s => s.UserId == user.Id));
        AddSites(user, siteIds, now);
        activity.Record(client.AgencyId, client.Id, actor.UserId, "user.invited", "user", $"{email} roles={roleIds.Count} sites={siteIds.Count} admin={request.MakeClientAdmin}");
        await db.SaveChangesAsync(ct);

        var admin = await AdminRoleIdAsync(actor, client.Id, ct);
        return (await MapAsync([(user, null, invite)], admin, ct))[0];
    }

    public async Task ResendInviteAsync(Actor actor, Guid userId, CancellationToken ct = default)
    {
        ClientScope.Require(actor, Permissions.UsersInvite);
        var user = await LoadAsync(actor, userId, ct);
        var invite = await PendingInviteOfAsync(user, ct);
        await invitations.ResendAsync(invite.Id, actor.Account, ct);
        activity.Record(user.AgencyId, user.ClientId, actor.UserId, "user.invite-resent", "user", user.Email);
        await db.SaveChangesAsync(ct);
    }

    public async Task RevokeInviteAsync(Actor actor, Guid userId, CancellationToken ct = default)
    {
        ClientScope.Require(actor, Permissions.UsersInvite);
        var user = await LoadAsync(actor, userId, ct);
        var invite = await PendingInviteOfAsync(user, ct);
        await invitations.RevokeAsync(invite.Id, actor.Account, ct);

        db.UserSites.RemoveRange(db.UserSites.Where(s => s.UserId == user.Id));
        db.Users.Remove(user);
        activity.Record(user.AgencyId, user.ClientId, actor.UserId, "user.invite-revoked", "user", user.Email);
        await db.SaveChangesAsync(ct);
    }

    public async Task<UserDto> AssignRolesAsync(Actor actor, Guid userId, AssignRolesRequest request, CancellationToken ct = default)
    {
        ClientScope.Require(actor, Permissions.UsersAssignRoles);
        var user = await LoadAsync(actor, userId, ct);
        var member = await MemberOfAsync(actor, user, ct);

        await tenant.SetMemberRolesAsync(actor.Account, user.ClientId, member.MembershipId, request.RoleIds, ct);
        cache.Invalidate(member.AccountId, user.ClientId);

        activity.Record(user.AgencyId, user.ClientId, actor.UserId, "user.roles-changed", "user", $"{user.Email} roles={request.RoleIds.Count}");
        user.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        return await MapMemberAsync(actor, user, ct);
    }

    public async Task<UserDto> AssignSitesAsync(Actor actor, Guid userId, AssignSitesRequest request, CancellationToken ct = default)
    {
        ClientScope.Require(actor, Permissions.UsersAssignRoles);
        var user = await LoadAsync(actor, userId, ct);
        await EnsureSitesBelongAsync(user.ClientId, request.SiteIds, ct);
        await EnsureMayGiveSitesAsync(actor, request.SiteIds, ct);

        var now = clock.GetUtcNow().UtcDateTime;
        db.UserSites.RemoveRange(db.UserSites.Where(s => s.UserId == user.Id));
        AddSites(user, request.SiteIds, now);
        user.UpdatedAt = now;
        activity.Record(user.AgencyId, user.ClientId, actor.UserId, "user.sites-changed", "user", $"{user.Email} sites={request.SiteIds.Count}");
        await db.SaveChangesAsync(ct);
        return await MapAnyAsync(actor, user, ct);
    }

    public async Task<UserDto> SetActiveAsync(Actor actor, Guid userId, bool active, CancellationToken ct = default)
    {
        ClientScope.Require(actor, Permissions.UsersManage);
        var user = await LoadAsync(actor, userId, ct);
        var member = await MemberOfAsync(actor, user, ct);

        await tenant.SetMemberActiveAsync(actor.Account, user.ClientId, member.MembershipId, active, ct);
        cache.Invalidate(member.AccountId, user.ClientId);

        activity.Record(user.AgencyId, user.ClientId, actor.UserId, active ? "user.activated" : "user.deactivated", "user", user.Email);
        user.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        return await MapMemberAsync(actor, user, ct);
    }

    public async Task RemoveAsync(Actor actor, Guid userId, CancellationToken ct = default)
    {
        ClientScope.Require(actor, Permissions.UsersManage);
        var user = await LoadAsync(actor, userId, ct);
        var member = await MemberOfAsync(actor, user, ct);

        // Tenant Service enforces who may remove whom (nobody removes themselves, an admin is only removed by someone who holds what an admin
        // holds, the client keeps one active admin) and refuses with its reason.
        await tenant.RemoveMemberAsync(actor.Account, user.ClientId, member.MembershipId, ct);
        cache.Invalidate(member.AccountId, user.ClientId);

        // Their row stays: it is their id in what they already did here (sign-offs, disputes raised, activity). Without a membership it is never
        // listed, and the sites they could see are gone, so being invited again starts them from nothing.
        db.UserSites.RemoveRange(db.UserSites.Where(s => s.UserId == user.Id));
        user.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        activity.Record(user.AgencyId, user.ClientId, actor.UserId, "user.removed", "user", user.Email);
        await db.SaveChangesAsync(ct);
    }

    public async Task<UserDto> SetClientAdminAsync(Actor actor, Guid userId, bool isAdmin, CancellationToken ct = default)
    {
        if (!(actor.IsAgency || actor.IsClientAdmin))
            throw new PortalException("Only a Client Admin can change admin status.", 403);
        var user = await LoadAsync(actor, userId, ct);
        var member = await MemberOfAsync(actor, user, ct);

        // Being a Client Admin is holding the Client Admin role, alongside whatever else they hold.
        var adminRole = await AdminRoleIdAsync(actor, user.ClientId, ct);
        var roleIds = member.Roles.Select(r => r.Id).Where(id => id != adminRole).ToList();
        if (isAdmin)
            roleIds.Add(adminRole);
        else if (roleIds.Count == 0)
            throw new PortalException("Give them another role before removing Client Admin.", 409);

        await tenant.SetMemberRolesAsync(actor.Account, user.ClientId, member.MembershipId, roleIds, ct);
        cache.Invalidate(member.AccountId, user.ClientId);

        activity.Record(user.AgencyId, user.ClientId, actor.UserId, isAdmin ? "user.admin-granted" : "user.admin-revoked", "user", user.Email);
        user.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        return await MapMemberAsync(actor, user, ct);
    }

    public async Task ResetAccessAsync(Actor actor, Guid userId, CancellationToken ct = default)
    {
        ClientScope.Require(actor, Permissions.UsersManage);
        var user = await LoadAsync(actor, userId, ct);
        activity.Record(user.AgencyId, user.ClientId, actor.UserId, "user.access-reset", "user", user.Email);
        await db.SaveChangesAsync(ct);
        // Someone who has not accepted yet gets a fresh invitation; everyone else gets a reset link from the identity service.
        if (user.AuthUserId is null)
            await invitations.ResendAsync((await PendingInviteOfAsync(user, ct)).Id, actor.Account, ct);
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

    /// <summary>The Tenant Service membership behind a person's row. Someone who has not accepted yet has none.</summary>
    private async Task<TenantMember> MemberOfAsync(Actor actor, ClientUser user, CancellationToken ct)
    {
        if (user.AuthUserId is not { } account)
            throw new PortalException("This person has not accepted their invitation yet. Revoke it and invite them again to change their roles.", 409);
        return (await tenant.ListMembersAsync(actor.Account, user.ClientId, ct)).FirstOrDefault(m => m.AccountId == account)
               ?? throw new PortalException("User not found.", 404);
    }

    private async Task<InviteInfo> PendingInviteOfAsync(ClientUser user, CancellationToken ct)
    {
        if (user.AuthUserId is not null)
            throw new PortalException("This user has already accepted the invitation.");
        return (await invitations.ListPendingAsync(user.ClientId, ct)).FirstOrDefault(i => string.Equals(i.Email, user.Email, StringComparison.OrdinalIgnoreCase))
               ?? throw new PortalException("There is no pending invitation for this user.", 404);
    }

    private async Task<Guid> AdminRoleIdAsync(Actor actor, Guid clientId, CancellationToken ct) =>
        (await tenant.ListRolesAsync(actor.Account, clientId, ct)).FirstOrDefault(r => r.IsSystemRole && r.Name == TenantRoleNames.ClientAdmin)?.Id
        ?? throw new PortalException("The Client Admin role is not available right now.", 503);

    private async Task EnsureSitesBelongAsync(Guid clientId, IReadOnlyCollection<Guid> siteIds, CancellationToken ct)
    {
        if (siteIds.Count == 0)
            return;
        var distinct = siteIds.Distinct().ToList();
        var count = await db.Sites.CountAsync(s => s.ClientId == clientId && distinct.Contains(s.Id), ct);
        if (count != distinct.Count)
            throw new PortalException("One or more sites do not belong to this client.");
    }

    /// <summary>
    /// The same ceiling as roles, for sites: someone who sees only some of the client's sites can't hand out the rest. Client Admins and
    /// agency staff see them all, so they are unaffected.
    /// </summary>
    private async Task EnsureMayGiveSitesAsync(Actor actor, IReadOnlyCollection<Guid> siteIds, CancellationToken ct)
    {
        if (siteIds.Count == 0 || actor.IsAgency || actor.IsClientAdmin)
            return;
        var mine = await db.UserSites.Where(a => a.UserId == actor.UserId).Select(a => a.SiteId).ToListAsync(ct);
        if (siteIds.Any(id => !mine.Contains(id)))
            throw new PortalException("You can only give access to sites you have access to yourself.", 403);
    }

    private void AddSites(ClientUser user, IEnumerable<Guid> siteIds, DateTime now)
    {
        foreach (var siteId in siteIds.Distinct())
            db.UserSites.Add(new UserSiteAssignment { AgencyId = user.AgencyId, UserId = user.Id, SiteId = siteId, CreatedAt = now, UpdatedAt = now });
    }

    /// <summary>
    /// The person's row among <paramref name="stubs"/> (this client's), found by login, else claimed by email (an invitation left it waiting),
    /// else created. Not saved.
    /// </summary>
    private ClientUser EnsureUser(Client client, List<ClientUser> stubs, Guid? account, string? email, string? fullName, DateTime now)
    {
        var normalized = (email ?? string.Empty).Trim().ToLowerInvariant();
        var user = (account is null ? null : stubs.FirstOrDefault(u => u.AuthUserId == account))
                   ?? stubs.FirstOrDefault(u => u.Email == normalized && u.AuthUserId is null);
        if (user is null)
        {
            user = new ClientUser
            {
                AgencyId = client.AgencyId, ClientId = client.Id, Email = normalized, CreatedAt = now, UpdatedAt = now,
                FullName = string.IsNullOrWhiteSpace(fullName) ? normalized.Split('@')[0] : fullName.Trim(),
            };
            db.Users.Add(user);
            stubs.Add(user);
        }
        if (account is not null && user.AuthUserId is null)
            user.AuthUserId = account;
        return user;
    }

    private async Task<UserDto> MapMemberAsync(Actor actor, ClientUser user, CancellationToken ct)
    {
        var member = await MemberOfAsync(actor, user, ct);
        return (await MapAsync([(user, member, null)], Guid.Empty, ct))[0];
    }

    private async Task<UserDto> MapAnyAsync(Actor actor, ClientUser user, CancellationToken ct)
    {
        if (user.AuthUserId is not null)
            return await MapMemberAsync(actor, user, ct);
        var invite = await PendingInviteOfAsync(user, ct);
        return (await MapAsync([(user, null, invite)], await AdminRoleIdAsync(actor, user.ClientId, ct), ct))[0];
    }

    private async Task<IReadOnlyList<UserDto>> MapAsync(
        IReadOnlyList<(ClientUser User, TenantMember? Member, InviteInfo? Invite)> rows, Guid adminRoleId, CancellationToken ct)
    {
        var ids = rows.Select(r => r.User.Id).ToList();
        var sites = await db.UserSites.Where(s => ids.Contains(s.UserId)).ToListAsync(ct);
        return rows.Select(r =>
        {
            var siteIds = sites.Where(s => s.UserId == r.User.Id).Select(s => s.SiteId).ToList();
            if (r.Member is { } m)
                return new UserDto(r.User.Id, r.User.Email, m.FullName ?? r.User.FullName, m.IsActive, m.Roles.Any(x => x.Name == TenantRoleNames.ClientAdmin),
                    false, r.User.LastLoginAt, m.Roles.Select(x => x.Id).ToList(), siteIds, m.RevokedIndividually);

            var invite = r.Invite!;
            return new UserDto(r.User.Id, r.User.Email, invite.Name ?? r.User.FullName, true, invite.RoleIds.Contains(adminRoleId),
                true, null, invite.RoleIds.ToList(), siteIds);
        }).ToList();
    }
}
