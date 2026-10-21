namespace ClientPortal.Domain.Entities;

/// <summary>A system allowed to push data into the portal (HRIS, another timekeeping or billing system). Authenticates with an API key.</summary>
public class IntegrationSource : BaseEntity
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Non-secret first half of the key (lookup); the secret half is stored only as a SHA-256 hash.</summary>
    public string KeyPrefix { get; set; } = string.Empty;

    public string KeyHash { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTime? LastUsedAt { get; set; }
}

public class Post : BaseEntity
{
    public Guid ClientId { get; set; }
    public Guid SiteId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    /// <summary>The kind of personnel the post needs ("Regular guard", "Detachment commander"), as the source names it.</summary>
    public string? Position { get; set; }

    public string? ExternalId { get; set; }
}

public class Guard : BaseEntity
{
    public Guid ClientId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? ExternalId { get; set; }
}

/// <summary>How many guards a post needs for a shift on a day (the "scheduled" side of scheduled vs actual).</summary>
public class ScheduledShift : BaseEntity
{
    public Guid ClientId { get; set; }
    public Guid SiteId { get; set; }
    public Guid PostId { get; set; }
    public DateOnly WorkDate { get; set; }
    public string ShiftName { get; set; } = string.Empty;
    public int RequiredHeadcount { get; set; }
    public string Source { get; set; } = string.Empty;

    /// <summary>When the shift starts and ends (local time; a night shift ends the next day). Null when the source has no fixed hours.</summary>
    public DateTime? StartAt { get; set; }

    public DateTime? EndAt { get; set; }

    /// <summary>Set from the planned manning (as opposed to a DTR batch's schedule); a newer plan replaces these rows.</summary>
    public bool Planned { get; set; }

    /// <summary>When the "post not covered" alert went out for this shift, so it goes out once.</summary>
    public DateTime? AlertedAt { get; set; }
}

public enum DtrStatus
{
    /// <summary>Received from the source; can still be corrected by the source.</summary>
    Pending = 0,

    /// <summary>Verified by the agency and locked: no further changes from any source.</summary>
    Verified = 1,

    /// <summary>The client signed off the verified period.</summary>
    SignedOff = 2,
}

public class DtrRecord : BaseEntity
{
    public Guid ClientId { get; set; }
    public Guid SiteId { get; set; }
    public Guid PostId { get; set; }
    public Guid GuardId { get; set; }
    public DateOnly WorkDate { get; set; }
    public string ShiftName { get; set; } = string.Empty;
    public DateTime? TimeIn { get; set; }
    public DateTime? TimeOut { get; set; }
    public int BreakMinutes { get; set; }
    public int LateMinutes { get; set; }
    public int UndertimeMinutes { get; set; }

    public decimal RegularHours { get; set; }
    public decimal OvertimeHours { get; set; }
    public decimal NightDiffHours { get; set; }
    public decimal HolidayHours { get; set; }

    public bool OvertimeApproved { get; set; }

    /// <summary>Regular, RestDay, Legal, Special, DoubleLegal, RestLegal, RestSpecial or RestDoubleLegal (see <see cref="DtrDayTypes"/>).</summary>
    public string DayType { get; set; } = DtrDayTypes.Regular;

    /// <summary>The part of <see cref="RegularHours"/> worked on a rest day.</summary>
    public decimal RestDayHours { get; set; }

    /// <summary><see cref="HolidayHours"/> split by kind of holiday.</summary>
    public decimal LegalHolidayHours { get; set; }

    public decimal SpecialHolidayHours { get; set; }

    /// <summary>The part of <see cref="OvertimeHours"/> worked on a holiday.</summary>
    public decimal HolidayOvertimeHours { get; set; }

    /// <summary>A day the person was due and did not come. Absent and leave days have no times and no hours worked.</summary>
    public bool Absent { get; set; }

    public decimal LeaveHours { get; set; }
    public string? LeaveType { get; set; }
    public bool LeavePaid { get; set; }

    public DateTime? ScheduledStart { get; set; }
    public DateTime? ScheduledEnd { get; set; }

    /// <summary>Day or Night, as the source says; null when it doesn't (the shift name and time-in decide then).</summary>
    public string? ShiftKind { get; set; }

    /// <summary>Regular, Reliever or Augmentation, from the person's deployment in the source; null when the source has none.</summary>
    public string? DeploymentRole { get; set; }

    /// <summary>For augmentation: the event or requesting party the day was for.</summary>
    public string? EventTag { get; set; }

    /// <summary>A day with no work on it (absent, on leave, or a rest day off).</summary>
    public bool IsDayOff => TimeIn is null && TimeOut is null;

    /// <summary>Which system pushed it, and its own id for the row; (AgencyId, Source, ExternalId) is unique so re-pushes are idempotent.</summary>
    public string Source { get; set; } = string.Empty;

    public string ExternalId { get; set; } = string.Empty;
    public DtrStatus Status { get; set; }
    public Guid? PeriodId { get; set; }
    public List<DtrPunch> Punches { get; set; } = [];
    public List<DtrAnomaly> Anomalies { get; set; } = [];
}

/// <summary>The day types a time log can carry. Strings, not an enum, so other sources and industries can send their own.</summary>
public static class DtrDayTypes
{
    public const string Regular = "Regular";
    public const string RestDay = "RestDay";
    public const string Legal = "Legal";
    public const string Special = "Special";
    public const string DoubleLegal = "DoubleLegal";
    public const string RestLegal = "RestLegal";
    public const string RestSpecial = "RestSpecial";
    public const string RestDoubleLegal = "RestDoubleLegal";

    public static bool IsRestDay(string? type) => type is RestDay or RestLegal or RestSpecial or RestDoubleLegal;

    public static bool IsLegal(string? type) => type is Legal or DoubleLegal or RestLegal or RestDoubleLegal;

    public static bool IsSpecial(string? type) => type is Special or RestSpecial;
}

/// <summary>The original clock timestamp the hours were computed from (audit backing for exports).</summary>
public class DtrPunch : BaseEntity
{
    public Guid DtrRecordId { get; set; }
    public DateTime At { get; set; }

    /// <summary>"in", "out", "break-start" or "break-end".</summary>
    public string Kind { get; set; } = string.Empty;
}

public enum AnomalyType
{
    MissingTimeOut = 0,
    MissingTimeIn = 1,
    DuplicatePunch = 2,
    UnapprovedOvertime = 3,
    Tardiness = 4,
    Undertime = 5,
}

public class DtrAnomaly : BaseEntity
{
    public Guid DtrRecordId { get; set; }
    public AnomalyType Type { get; set; }
    public string? Detail { get; set; }
}

public enum PeriodStatus
{
    Verified = 1,
    SignedOff = 2,
}

/// <summary>A date range the agency verified (and locked) for a client, optionally narrowed to one site; the client then signs it off.</summary>
public class DtrPeriod : BaseEntity
{
    public Guid ClientId { get; set; }
    public Guid? SiteId { get; set; }
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public PeriodStatus Status { get; set; }
    public string VerifiedBy { get; set; } = string.Empty;
    public DateTime VerifiedAt { get; set; }
    public string? SignedOffBy { get; set; }
    public Guid? SignedOffByUserId { get; set; }
    public DateTime? SignedOffAt { get; set; }
}

/// <summary>A client reviewer's comment on a time-log line ("this guard was not on duty that night").</summary>
public class DtrFlag : BaseEntity
{
    public Guid DtrRecordId { get; set; }
    public Guid ClientId { get; set; }
    public Guid UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string Comment { get; set; } = string.Empty;
    public DateTime At { get; set; }
    public bool Resolved { get; set; }
}
