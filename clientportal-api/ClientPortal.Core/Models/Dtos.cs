using ClientPortal.Domain.Entities;

namespace ClientPortal.Core.Models;

public sealed record LoginRequest(string Email, string Password);
public sealed record AcceptInviteRequest(string Token, string Password);
public sealed record ForgotPasswordRequest(string Email);
public sealed record ResetPasswordRequest(string Email, string Token, string NewPassword);
public sealed record RefreshRequest(string RefreshToken);

public sealed record AuthResult(string AccessToken, string RefreshToken, DateTime ExpiresAt, DateTime RefreshExpiresAt, SessionUser User);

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
