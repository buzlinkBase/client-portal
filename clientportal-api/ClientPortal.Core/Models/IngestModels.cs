namespace ClientPortal.Core.Models;

public sealed record ClientIngest(string ExternalId, string Code, string Name);
public sealed record SiteIngest(string ExternalId, string ClientExternalId, string Code, string Name);
public sealed record PostIngest(string ExternalId, string SiteExternalId, string Code, string Name, string? Position = null);
public sealed record GuardIngest(string ExternalId, string ClientExternalId, string Code, string FullName);
public sealed record ScheduleIngest(string PostExternalId, DateOnly WorkDate, string ShiftName, int RequiredHeadcount);

public sealed record PunchIngest(DateTime At, string Kind);

public sealed record DtrIngest(
    string ExternalId,
    string ClientExternalId,
    string SiteExternalId,
    string PostExternalId,
    string GuardExternalId,
    DateOnly WorkDate,
    string ShiftName,
    DateTime? TimeIn,
    DateTime? TimeOut,
    int BreakMinutes,
    int LateMinutes,
    int UndertimeMinutes,
    decimal RegularHours,
    decimal OvertimeHours,
    decimal NightDiffHours,
    decimal HolidayHours,
    bool OvertimeApproved,
    IReadOnlyList<PunchIngest>? Punches,
    // Optional detail; a source that leaves it out gets an ordinary worked day. RegularHours includes RestDayHours, and
    // HolidayHours = LegalHolidayHours + SpecialHolidayHours.
    string? DayType = null,
    decimal RestDayHours = 0,
    decimal LegalHolidayHours = 0,
    decimal SpecialHolidayHours = 0,
    decimal HolidayOvertimeHours = 0,
    bool Absent = false,
    decimal LeaveHours = 0,
    string? LeaveType = null,
    bool LeavePaid = false,
    DateTime? ScheduledStart = null,
    DateTime? ScheduledEnd = null,
    string? ShiftKind = null,
    string? DeploymentRole = null,
    string? EventTag = null);

/// <summary>The agency's name and logo, as its HRIS company has them. A missing logo means "no logo" (the full state is sent each time).</summary>
public sealed record BrandingIngest(string? Name, string? LogoBase64);

/// <summary>What a browser needs to show the agency's brand. <see cref="Version"/> changes with the logo, for caching.</summary>
public sealed record BrandingDto(Guid AgencyId, string Name, bool HasLogo, int Version);

public sealed record IngestRowError(string ExternalId, string Error);
public sealed record IngestResult(int Accepted, int Rejected, IReadOnlyList<IngestRowError> Errors);

public sealed record CreateSourceRequest(string Name);
public sealed record SourceDto(Guid Id, string Name, string KeyPrefix, bool IsActive, DateTime? LastUsedAt);

/// <summary>Returned once, when a key is created or rotated: the secret is never shown again.</summary>
public sealed record SourceKeyDto(SourceDto Source, string ApiKey);
