//// Do not move or rename: MassTransit routes by the full type name, so these have to stay in Onepunch.Common.Lib.DTO to be the same messages HRIS
//// publishes and reads (tenantstore/Services/Shared/Onepunch.Common.Lib/DTO/ClientPortalAttendance.cs). Only the data is copied here.
//namespace Onepunch.Common.Lib.DTO;

//public sealed record PortalClientRow(string ExternalId, string Code, string Name);

//public sealed record PortalSiteRow(string ExternalId, string ClientExternalId, string Code, string Name);

//public sealed record PortalPostRow(string ExternalId, string SiteExternalId, string Code, string Name, string? Position = null);

//public sealed record PortalGuardRow(string ExternalId, string ClientExternalId, string Code, string FullName);

//public sealed record PortalScheduleRow(string PostExternalId, DateOnly WorkDate, string ShiftName, int RequiredHeadcount);

//public sealed record PortalPunchRow(DateTime At, string Kind);

//public sealed record PortalDtrRow(
//    string ExternalId,
//    string ClientExternalId,
//    string SiteExternalId,
//    string PostExternalId,
//    string GuardExternalId,
//    DateOnly WorkDate,
//    string ShiftName,
//    DateTime? TimeIn,
//    DateTime? TimeOut,
//    int BreakMinutes,
//    int LateMinutes,
//    int UndertimeMinutes,
//    decimal RegularHours,
//    decimal OvertimeHours,
//    decimal NightDiffHours,
//    decimal HolidayHours,
//    bool OvertimeApproved,
//    IReadOnlyList<PortalPunchRow> Punches,
//    // Added later; older HRIS builds leave them at their defaults. RegularHours still includes RestDayHours, and
//    // HolidayHours = LegalHolidayHours + SpecialHolidayHours.
//    string DayType = "Regular",
//    decimal RestDayHours = 0,
//    decimal LegalHolidayHours = 0,
//    decimal SpecialHolidayHours = 0,
//    decimal HolidayOvertimeHours = 0,
//    bool Absent = false,
//    decimal LeaveHours = 0,
//    string? LeaveType = null,
//    bool LeavePaid = false,
//    DateTime? ScheduledStart = null,
//    DateTime? ScheduledEnd = null,
//    // Null from older HRIS builds, so the portal falls back to reading the shift name and time-in.
//    string? ShiftKind = null,
//    string? DeploymentRole = null,
//    string? EventTag = null);

//public sealed record PortalRowError(string ExternalId, string Error);

///// <summary>Posted DTR rows HRIS adds or replaces, with the parents they need. A large batch arrives as several parts.</summary>
//public record ClientPortalAttendanceUpserted
//{
//    /// <summary>The HRIS company, which is the portal's agency.</summary>
//    public Guid TenantId { get; set; }

//    public string BatchCode { get; set; } = string.Empty;

//    /// <summary>Approved, PunchChanged or Resend.</summary>
//    public string Reason { get; set; } = string.Empty;

//    public int Part { get; set; } = 1;
//    public int Parts { get; set; } = 1;
//    public List<PortalClientRow> Clients { get; set; } = [];
//    public List<PortalSiteRow> Sites { get; set; } = [];
//    public List<PortalPostRow> Posts { get; set; } = [];
//    public List<PortalGuardRow> Guards { get; set; } = [];
//    public List<PortalScheduleRow> Schedules { get; set; } = [];
//    public List<PortalDtrRow> Records { get; set; } = [];
//    public DateTime OccurredAtUtc { get; set; }
//}

///// <summary>DTR rows HRIS deleted or unposted.</summary>
//public record ClientPortalAttendanceRemoved
//{
//    public Guid TenantId { get; set; }
//    public string BatchCode { get; set; } = string.Empty;

//    /// <summary>BatchDeleted, Unposted or LeaveChanged.</summary>
//    public string Reason { get; set; } = string.Empty;

//    public int Part { get; set; } = 1;
//    public int Parts { get; set; } = 1;
//    public List<string> RecordExternalIds { get; set; } = [];
//    public DateTime OccurredAtUtc { get; set; }
//}

///// <summary>The portal's answer to one upsert or removal message: what it accepted and what it refused.</summary>
//public record ClientPortalAttendanceResult
//{
//    public const string Upsert = "Upsert";
//    public const string Remove = "Remove";

//    public Guid TenantId { get; set; }
//    public string BatchCode { get; set; } = string.Empty;

//    /// <summary>Upsert or Remove.</summary>
//    public string Operation { get; set; } = string.Empty;

//    public int Part { get; set; } = 1;
//    public int Parts { get; set; } = 1;
//    public int Records { get; set; }
//    public int Accepted { get; set; }
//    public int Rejected { get; set; }
//    public List<PortalRowError> Errors { get; set; } = [];
//    public DateTime AtUtc { get; set; }
//}
