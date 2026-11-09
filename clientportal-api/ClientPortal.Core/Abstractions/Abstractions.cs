using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Abstractions;

/// <summary>Persistence port used by the services; implemented by the EF context in Infrastructure.</summary>
public interface IPortalDb
{
    DbSet<Client> Clients { get; }
    DbSet<Site> Sites { get; }
    DbSet<ModuleSwitch> ModuleSwitches { get; }
    DbSet<ClientUser> Users { get; }
    DbSet<ClientRole> Roles { get; }
    DbSet<ClientRolePermission> RolePermissions { get; }
    DbSet<ClientUserRole> UserRoles { get; }
    DbSet<UserSiteAssignment> UserSites { get; }
    DbSet<ActivityLog> Activity { get; }
    DbSet<IntegrationSource> IntegrationSources { get; }
    DbSet<Post> Posts { get; }
    DbSet<Guard> Guards { get; }
    DbSet<ScheduledShift> ScheduledShifts { get; }
    DbSet<DtrRecord> DtrRecords { get; }
    DbSet<DtrPunch> DtrPunches { get; }
    DbSet<DtrAnomaly> DtrAnomalies { get; }
    DbSet<DtrPeriod> DtrPeriods { get; }
    DbSet<DtrFlag> DtrFlags { get; }
    DbSet<GuardDocument> GuardDocuments { get; }
    DbSet<Notice> Notices { get; }
    DbSet<Rating> Ratings { get; }
    DbSet<ManpowerRequest> ManpowerRequests { get; }
    DbSet<AgencySetting> AgencySettings { get; }
    DbSet<AgencyBranding> AgencyBrandings { get; }
    DbSet<ExpiryAlertLog> ExpiryAlertLogs { get; }
    DbSet<PortalNotification> Notifications { get; }
    DbSet<PortalNotificationRead> NotificationReads { get; }
    DbSet<LivePunch> LivePunches { get; }
    DbSet<PostAssignment> PostAssignments { get; }

    Task<int> SaveChangesAsync(CancellationToken ct = default);

    /// <summary>Forgets every tracked entity, so a retry after a failed save starts from what is really in the database.</summary>
    void ResetTracking();
}

public interface IEmailSender
{
    Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default);
}

/// <summary>A signed-in session issued by the identity service (AuthApi). The access token is what the portal's API accepts.</summary>
public sealed record IdentitySession(
    string AccessToken, DateTime AccessTokenExpiresAt, string RefreshToken, DateTime RefreshTokenExpiresAt, Guid AccountId, string Email);

/// <summary>
/// Who people are and how they prove it: passwords, lockout, sessions and reset links belong to the platform's AuthApi, not the
/// portal. The portal decides what a signed-in person may do (their client, roles and sites).
/// </summary>
public interface IIdentityProvider
{
    Task<IdentitySession> LoginAsync(string email, string password, CancellationToken ct = default);
    Task<IdentitySession> RefreshAsync(string refreshToken, CancellationToken ct = default);
    Task LogoutAsync(string refreshToken, CancellationToken ct = default);
    Task ForgotPasswordAsync(string email, CancellationToken ct = default);
    Task ResetPasswordAsync(string email, string token, string newPassword, CancellationToken ct = default);
}

/// <summary>The address of the person whose request is being handled, so the identity service can rate-limit people rather than this one server.</summary>
public interface IClientAddress
{
    string? Current { get; }
}

/// <summary>Where the identity service is and how the portal proves itself to it (configuration section <c>ClientAuth</c>).</summary>
public class ClientAuthSettings
{
    public const string Section = "ClientAuth";

    /// <summary>Base address of AuthApi. Falls back to <c>AgencyAuth:AuthServiceUrl</c>, the same service.</summary>
    public string AuthServiceUrl { get; set; } = string.Empty;

    /// <summary>Shared secret presented as <c>X-Portal-Key</c> on every call to AuthApi; without it AuthApi answers nothing.</summary>
    public string ServiceKey { get; set; } = string.Empty;

    /// <summary>The audience of client tokens. Agency (HRIS) tokens have another, so neither can stand in for the other.</summary>
    public string Audience { get; set; } = "Onepunch.ClientPortal";
}

/// <summary>Who is calling: a client user, or agency staff acting on behalf of the agency.</summary>
public sealed record Actor(
    Guid AgencyId, Guid? ClientId, Guid? UserId, string Name, bool IsAgency, bool IsClientAdmin, IReadOnlySet<string> Permissions,
    IReadOnlySet<string>? AgencyPermissions = null, Guid? AccountId = null)
{
    // A client admin's Permissions already hold every permission of the sections the agency switched on, so there is no admin shortcut here:
    // a section switched off stays off for admins too.
    public bool Has(string permission) => IsAgency || Permissions.Contains(permission);

    /// <summary>
    /// The caller's login in AuthApi, which is who Tenant Service knows them as. For a client user <see cref="UserId"/> is the portal's own
    /// id for them, so this is the id the token carried; for agency staff the two are the same.
    /// </summary>
    public Guid Account => AccountId ?? (IsAgency ? UserId : null) ?? throw new PortalException("Unauthorized.", 401);

    /// <summary>
    /// Whether this agency user holds a specific agency-side permission (for example <c>clientportal:Operations:Manage</c>).
    /// Client users never do. A test or system actor created without a permission set holds none.
    /// </summary>
    public bool AgencyCan(string permission) => IsAgency && AgencyPermissions is not null && AgencyPermissions.Contains(permission);
}

/// <summary>Agency-side portal permissions, carried on the HRIS token. The Owner role holds all of them.</summary>
public static class AgencyPermissions
{
    public const string ManageClients = "clientportal:Client:Manage";

    /// <summary>Guard documents, notices, ratings scorecards and manpower requests.</summary>
    public const string OperationsView = "clientportal:Operations:View";

    public const string OperationsManage = "clientportal:Operations:Manage";

    public static readonly IReadOnlyList<string> All =
        [ManageClients, OperationsView, OperationsManage];
}

/// <summary>Where uploaded files (guard documents) live. Keys are generated by the portal, never taken from a file name.</summary>
public interface IFileStore
{
    Task SaveAsync(string key, Stream content, string contentType, CancellationToken ct = default);
    Task<Stream?> OpenAsync(string key, CancellationToken ct = default);

    /// <summary>Deletes every file under a folder (an agency's, when its account is erased). Returns how many went; none is not an error.</summary>
    Task<int> DeleteFolderAsync(string folder, CancellationToken ct = default);
}

/// <summary>An authenticated integration pushing data (resolved from its API key).</summary>
public sealed record IngestContext(Guid AgencyId, Guid SourceId, string SourceName);

public class PortalException(string message, int status = 400, string? code = null) : Exception(message)
{
    public int Status { get; } = status;

    /// <summary>A stable, machine-readable reason (see <see cref="PortalErrorCodes"/>) for the few refusals the front end words itself.</summary>
    public string? Code { get; } = code;
}

public static class PortalErrorCodes
{
    /// <summary>The agency that runs this client is suspended or on hold: nobody of its clients can use the portal for now.</summary>
    public const string AgencySuspended = "agency_suspended";

    public const string AgencySuspendedMessage = "This company's account is currently suspended. Please contact the company.";

    public static PortalException AgencySuspendedError() => new(AgencySuspendedMessage, 403, AgencySuspended);
}

public class PortalSettings
{
    public const string Section = "Portal";
    public string PortalBaseUrl { get; set; } = "http://localhost:3300";
    public int InviteExpiryDays { get; set; } = 7;
    public int MinPasswordLength { get; set; } = 10;

    /// <summary>Sign-in, invite and password-reset attempts allowed per client address per minute.</summary>
    public int AuthRateLimitPerMinute { get; set; } = 10;

    /// <summary>Ingestion requests allowed per API key per minute.</summary>
    public int IngestRateLimitPerMinute { get; set; } = 300;

    /// <summary>Largest request body accepted, in bytes (uploads are capped separately).</summary>
    public long MaxRequestBodyBytes { get; set; } = 15 * 1024 * 1024;

    /// <summary>Turn off the daily reminder and alert worker, for example on a second API server or in tests.</summary>
    public bool RunBackgroundJobs { get; set; } = true;

    /// <summary>Minutes after a shift starts before a missing guard counts as late rather than "not yet in".</summary>
    public int LateGraceMinutes { get; set; } = 15;

    /// <summary>Minutes after a shift starts with no punch before an expected guard counts as absent.</summary>
    public int AbsentAfterMinutes { get; set; } = 120;

    /// <summary>Minutes after a shift starts with fewer people than required before the "post not covered" alert goes out.</summary>
    public int UncoveredAlertMinutes { get; set; } = 30;

    /// <summary>Addresses of reverse proxies whose X-Forwarded-For header is trusted (so rate limits see the real client address).</summary>
    public string[] TrustedProxies { get; set; } = [];

    /// <summary>Hour of the day (Philippine time) the guard-document alert run happens.</summary>
    public int ReminderHour { get; set; } = 8;
    public long MaxUploadBytes { get; set; } = 10 * 1024 * 1024;

    /// <summary>How long a notification stays in the bell's history before it is deleted (with who read it).</summary>
    public int NotificationRetentionDays { get; set; } = 90;
}

