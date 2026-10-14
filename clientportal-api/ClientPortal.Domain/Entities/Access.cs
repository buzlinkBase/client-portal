namespace ClientPortal.Domain.Entities;

public abstract class BaseEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The agency (HRIS company) that owns this row. Every row is scoped by it.</summary>
    public Guid AgencyId { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public enum PortalModule
{
    /// <summary>Always on: user, role and profile management for the client.</summary>
    Access = 0,
    TimeLogs = 1,
    Invoicing = 2,
    Payments = 3,
    Disputes = 4,
    Reports = 5,
    IncidentReports = 6,
    Training = 7,
    Quotations = 8,
    DocumentVault = 9,
    Manpower = 10,
    Ratings = 11,
    NoticeBoard = 12,
}

public class Client : BaseEntity
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    /// <summary>Id of the client in the pushing system (HRIS ClientId); null for portal-native clients.</summary>
    public string? ExternalId { get; set; }

    public bool IsActive { get; set; } = true;
}

public class Site : BaseEntity
{
    public Guid ClientId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? ExternalId { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Agency-controlled on/off switch for a portal section, per client.</summary>
public class ModuleSwitch : BaseEntity
{
    public Guid ClientId { get; set; }
    public PortalModule Module { get; set; }
    public bool Enabled { get; set; }
}

public class ClientUser : BaseEntity
{
    public Guid ClientId { get; set; }

    /// <summary>Unique across the whole portal (a person belongs to exactly one client). Stored lower-case.</summary>
    public string Email { get; set; } = string.Empty;

    public string FullName { get; set; } = string.Empty;

    /// <summary>
    /// The person's login in AuthApi (the <c>sub</c> of their token). Null until they accept the invitation, which is what
    /// "invite pending" means. Passwords, lockout and sessions live in AuthApi; this row only says who they are in the portal.
    /// </summary>
    public Guid? AuthUserId { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Client Admin: holds every permission of the client's enabled modules and manages its users.</summary>
    public bool IsClientAdmin { get; set; }

    public DateTime? LastLoginAt { get; set; }
    public string? InvitedBy { get; set; }
}

public class ClientRole : BaseEntity
{
    public Guid ClientId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsBuiltIn { get; set; }
    public List<ClientRolePermission> Permissions { get; set; } = [];
}

public class ClientRolePermission : BaseEntity
{
    public Guid RoleId { get; set; }
    public string Permission { get; set; } = string.Empty;
}

public class ClientUserRole : BaseEntity
{
    public Guid UserId { get; set; }
    public Guid RoleId { get; set; }
}

/// <summary>Limits which sites' DTRs a client user can see and review.</summary>
public class UserSiteAssignment : BaseEntity
{
    public Guid UserId { get; set; }
    public Guid SiteId { get; set; }
}

public class ClientUserInvite : BaseEntity
{
    public Guid ClientId { get; set; }
    public Guid UserId { get; set; }

    /// <summary>SHA-256 of the emailed token; the raw token is never stored.</summary>
    public string TokenHash { get; set; } = string.Empty;

    public DateTime ExpiresAt { get; set; }
    public DateTime? AcceptedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public string? InvitedBy { get; set; }
}

public class ActivityLog : BaseEntity
{
    public Guid ClientId { get; set; }
    public Guid? UserId { get; set; }
    public string Action { get; set; } = string.Empty;

    /// <summary>Who did it, as a name: agency users have no row in this database, so the name is kept with the entry.</summary>
    public string? ActorName { get; set; }
    public string? Entity { get; set; }

    /// <summary>The record the action was about (an invoice, a payment...), so its change history can be listed.</summary>
    public Guid? EntityId { get; set; }

    public string? Detail { get; set; }
    public string? Ip { get; set; }
    public DateTime At { get; set; }
}

