namespace ClientPortal.Core.Abstractions;

// Who belongs to a client and what they may do there is held by the platform's Tenant Service, and
// people are invited through Auth Service. These are the portal's ports to them; the portal keeps what
// is truly its own: the clients' data, module switches and site assignments.

/// <summary>Built-in role names Tenant Service seeds for every client.</summary>
public static class TenantRoleNames
{
    public const string ClientAdmin = "Client Admin";
}

/// <summary>
/// What one person may do within one client, as Tenant Service answers it. <see cref="Permissions"/> are Tenant Service's
/// own codes (see <c>PermissionCodes</c> for the portal's names) and are empty unless <see cref="IsActive"/>.
/// </summary>
public sealed record ClientAccessInfo(
    Guid ClientId, string ClientName, Guid AgencyId, string Status, IReadOnlyList<string> Roles, IReadOnlyList<string> Permissions)
{
    public bool IsActive => Status == "Active";

    public bool IsClientAdmin => Roles.Contains(TenantRoleNames.ClientAdmin);
}

public sealed record TenantRoleRef(Guid Id, string Name);

public sealed record TenantMember(
    Guid MembershipId, Guid AccountId, string? FullName, string? Email, string Status, IReadOnlyList<TenantRoleRef> Roles)
{
    public bool IsActive => Status == "Active";
}

public sealed record TenantPermission(Guid Id, string Code);

public sealed record TenantRole(Guid Id, string Name, string Description, bool IsSystemRole, IReadOnlyList<TenantPermission> Permissions);

/// <summary>A custom role from before people moved to Tenant Service: its name and the permission codes it carried.</summary>
public sealed record LegacyRole(string Name, string? Description, IReadOnlyList<string> PermissionCodes);

/// <summary>A person who already had access to the client, with the names of the roles they held (built-in ones, or the client's own).</summary>
public sealed record LegacyMember(Guid AccountId, string? Email, string? FullName, bool Active, IReadOnlyList<string> RoleNames);

/// <summary>What Tenant Service did with an import. Anything it could not do is in <see cref="Warnings"/>.</summary>
public sealed record AccessImportReport(int RolesCreated, int RolesAlreadyThere, int MembersGranted, IReadOnlyList<string> Warnings);

/// <summary>
/// Tenant Service, as the portal uses it. The <c>actingAccount</c> of every management call is the AuthApi account id of the person
/// the portal has authenticated; Tenant Service decides from what they hold in the client whether they may do it, and refuses with a
/// <see cref="PortalException"/> carrying its reason.
/// </summary>
public interface ITenantAccess
{
    /// <summary>What this account may do within the client, or null when they have no standing there.</summary>
    Task<ClientAccessInfo?> ResolveAsync(Guid accountId, Guid clientId, CancellationToken ct = default);

    /// <summary>Every client the account belongs to.</summary>
    Task<IReadOnlyList<ClientAccessInfo>> ListForAccountAsync(Guid accountId, CancellationToken ct = default);

    /// <summary>Tells Tenant Service about a client (creating it, or updating its name and active flag).</summary>
    Task UpsertClientAsync(Guid agencyId, Guid clientId, string? externalId, string name, bool active, CancellationToken ct = default);

    Task<IReadOnlyList<TenantMember>> ListMembersAsync(Guid actingAccount, Guid clientId, CancellationToken ct = default);
    Task SetMemberRolesAsync(Guid actingAccount, Guid clientId, Guid membershipId, IReadOnlyCollection<Guid> roleIds, CancellationToken ct = default);
    Task SetMemberActiveAsync(Guid actingAccount, Guid clientId, Guid membershipId, bool active, CancellationToken ct = default);
    Task RemoveMemberAsync(Guid actingAccount, Guid clientId, Guid membershipId, CancellationToken ct = default);

    Task<IReadOnlyList<TenantRole>> ListRolesAsync(Guid actingAccount, Guid clientId, CancellationToken ct = default);

    /// <summary>Every permission a client role may carry (the client side of Tenant Service's catalog).</summary>
    Task<IReadOnlyList<TenantPermission>> ListPermissionsAsync(Guid actingAccount, Guid clientId, CancellationToken ct = default);

    /// <summary>Creates a custom role (<paramref name="roleId"/> null) or saves an existing one's name, description and permissions.</summary>
    Task<TenantRole> SaveRoleAsync(
        Guid actingAccount, Guid clientId, Guid? roleId, string name, string? description, IReadOnlyCollection<Guid> permissionIds, CancellationToken ct = default);

    Task DeleteRoleAsync(Guid actingAccount, Guid clientId, Guid roleId, CancellationToken ct = default);

    /// <summary>
    /// Brings a client's existing people and custom roles over (the one-time move from the portal's own tables). Additive and safe to repeat:
    /// roles that exist are left alone, and a person keeps any role they already hold. The client must already be known (<see cref="UpsertClientAsync"/>).
    /// </summary>
    Task<AccessImportReport> ImportClientAsync(
        Guid clientId, IReadOnlyList<LegacyRole> customRoles, IReadOnlyList<LegacyMember> members, CancellationToken ct = default);
}

public sealed record InviteInfo(Guid Id, Guid ClientId, string Email, string? Name, IReadOnlyList<Guid> RoleIds, DateTime ExpiresAt, DateTime SentAt);

/// <summary>What the accept-invitation page shows. <see cref="AccountExists"/>: the person only needs to confirm, not choose a password.</summary>
public sealed record InvitePreview(string Email, string? Name, string ClientName, string CompanyName, bool Valid, bool AccountExists, DateTime ExpiresAt);

/// <summary><see cref="AccountCreated"/> is false when the email already had a login, which keeps its password.</summary>
public sealed record AcceptedInvite(Guid AccountId, Guid ClientId, bool AccountCreated);

/// <summary>Invitations of client users, which Auth Service owns (the link, the login, the email).</summary>
public interface IInvitations
{
    Task<InviteInfo> InviteAsync(Guid invitingAccount, Guid clientId, string email, string? fullName, IReadOnlyCollection<Guid> roleIds, CancellationToken ct = default);
    Task<IReadOnlyList<InviteInfo>> ListPendingAsync(Guid clientId, CancellationToken ct = default);
    Task<InviteInfo> ResendAsync(Guid invitationId, Guid actingAccount, CancellationToken ct = default);
    Task RevokeAsync(Guid invitationId, Guid actingAccount, CancellationToken ct = default);
    Task<InvitePreview?> PreviewAsync(string token, CancellationToken ct = default);
    Task<AcceptedInvite> AcceptAsync(string token, string? fullName, string? password, CancellationToken ct = default);
}
