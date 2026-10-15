using ClientPortal.Domain.Entities;

namespace ClientPortal.Core.Models;

/// <summary><paramref name="ClientId"/>: which of their clients to sign in to, for someone who belongs to several (the first otherwise).</summary>
public sealed record LoginRequest(string Email, string Password, Guid? ClientId = null);

/// <summary>A new person's name is taken from the invitation unless they type one; an existing account needs no password.</summary>
public sealed record AcceptInviteRequest(string Token, string? Password = null, string? FullName = null);
public sealed record ForgotPasswordRequest(string Email);
public sealed record ResetPasswordRequest(string Email, string Token, string NewPassword);
public sealed record RefreshRequest(string RefreshToken, Guid? ClientId = null);

/// <summary>A client the person can work in. <see cref="AuthResult.Clients"/> lists them all so a person in several can pick.</summary>
public sealed record ClientChoice(Guid Id, string Name);

public sealed record AuthResult(
    string AccessToken, string RefreshToken, DateTime ExpiresAt, DateTime RefreshExpiresAt, SessionUser User, IReadOnlyList<ClientChoice>? Clients = null);

/// <summary>What the accept-invitation page shows before asking for anything.</summary>
public sealed record InvitePreviewDto(string Email, string? Name, string ClientName, string CompanyName, bool Valid, bool AccountExists);

public sealed record SessionUser(Guid Id, Guid ClientId, string Email, string FullName, bool IsClientAdmin, IReadOnlyCollection<string> Permissions);

public sealed record InviteUserRequest(string Email, string FullName, IReadOnlyList<Guid>? RoleIds, IReadOnlyList<Guid>? SiteIds, bool MakeClientAdmin);
public sealed record AssignRolesRequest(IReadOnlyList<Guid> RoleIds);
public sealed record AssignSitesRequest(IReadOnlyList<Guid> SiteIds);
public sealed record SetActiveRequest(bool Active);
public sealed record SetAdminRequest(bool IsClientAdmin);

public sealed record UserDto(
    Guid Id, string Email, string FullName, bool IsActive, bool IsClientAdmin, bool InvitePending,
    DateTime? LastLoginAt, IReadOnlyList<Guid> RoleIds, IReadOnlyList<Guid> SiteIds);

public sealed record RoleRequest(string Name, string? Description, IReadOnlyList<string> Permissions);
public sealed record RoleDto(Guid Id, string Name, string? Description, bool IsBuiltIn, IReadOnlyList<string> Permissions);

public sealed record PermissionInfo(string Key, PortalModule Module, string Description, bool Available);

public sealed record CreateClientRequest(
    string Code, string Name, string? ExternalId, string AdminEmail, string AdminName, IReadOnlyList<PortalModule>? EnabledModules);
public sealed record ClientDto(Guid Id, string Code, string Name, string? ExternalId, bool IsActive);
public sealed record SetModulesRequest(IReadOnlyDictionary<PortalModule, bool> Modules);
public sealed record SiteRequest(string Code, string Name, string? ExternalId);
public sealed record SiteDto(Guid Id, string Code, string Name, bool IsActive);
