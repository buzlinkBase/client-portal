namespace ClientPortal.Core.Models;

public sealed record ClientIngest(string ExternalId, string Code, string Name);
public sealed record SiteIngest(string ExternalId, string ClientExternalId, string Code, string Name);
public sealed record PostIngest(string ExternalId, string SiteExternalId, string Code, string Name);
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
    IReadOnlyList<PunchIngest>? Punches);

public sealed record IngestRowError(string ExternalId, string Error);
public sealed record IngestResult(int Accepted, int Rejected, IReadOnlyList<IngestRowError> Errors);

public sealed record CreateSourceRequest(string Name);
public sealed record SourceDto(Guid Id, string Name, string KeyPrefix, bool IsActive, DateTime? LastUsedAt);

/// <summary>Returned once, when a key is created or rotated: the secret is never shown again.</summary>
public sealed record SourceKeyDto(SourceDto Source, string ApiKey);
