namespace ClientPortal.Domain.Entities;

public enum GuardDocumentKind
{
    License = 0,
    Clearance = 1,
    MedicalCertificate = 2,
    SafetyCredential = 3,
    Other = 4,
}

/// <summary>A credential of a deployed guard (license, clearance, medical certificate...) kept in the vault, with the date it stops being valid.</summary>
public class GuardDocument : BaseEntity
{
    public Guid ClientId { get; set; }
    public Guid GuardId { get; set; }
    public GuardDocumentKind Kind { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Number { get; set; }
    public DateOnly? IssuedOn { get; set; }
    public DateOnly? ExpiresOn { get; set; }
    public string FileKey { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string FileContentType { get; set; } = string.Empty;
    public string UploadedBy { get; set; } = string.Empty;
}

/// <summary>An announcement for clients: holiday schedules, operational updates, emergency procedures.</summary>
public class Notice : BaseEntity
{
    /// <summary>Null = shown to every client of the agency.</summary>
    public Guid? ClientId { get; set; }

    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public bool Pinned { get; set; }
    public DateTime PublishAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
}

/// <summary>A client's 1-5 star rating of a site's service, or of one guard, for a month. A person's rating of the same target in the same month replaces their earlier one.</summary>
public class Rating : BaseEntity
{
    public Guid ClientId { get; set; }
    public Guid? SiteId { get; set; }
    public Guid? GuardId { get; set; }

    /// <summary>"yyyy-MM".</summary>
    public string Period { get; set; } = string.Empty;

    public int Stars { get; set; }
    public string? Comment { get; set; }
    public Guid UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
}

/// <summary>Settings that belong to the agency as a whole.</summary>
public class AgencySetting : BaseEntity
{
    /// <summary>Comma-separated addresses that get the guard-document expiry alerts (HR).</summary>
    public string VaultAlertEmails { get; set; } = string.Empty;

    /// <summary>Comma-separated addresses that get the "post not covered" alerts (operations).</summary>
    public string CoverageAlertEmails { get; set; } = string.Empty;
}

/// <summary>
/// How the agency presents itself to its clients: the name and logo of its HRIS company, pushed by HRIS (see the ingest endpoint). One row
/// per agency. The logo is a small image kept with the row (PNG, JPEG or WebP; never SVG, which can carry script).
/// </summary>
public class AgencyBranding : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? LogoContentType { get; set; }
    public byte[]? Logo { get; set; }

    /// <summary>Changes whenever the name or logo does, so a browser knows when to fetch the logo again.</summary>
    public int Version { get; set; }
}

/// <summary>Remembers that an expiry alert for a document and warning step was sent, so each step is sent once.</summary>
public class ExpiryAlertLog : BaseEntity
{
    public Guid DocumentId { get; set; }

    /// <summary>The step reached: 60, 30, 14, 7 days before expiry, or 0 for expired.</summary>
    public int ThresholdDays { get; set; }

    public DateTime SentAt { get; set; }
}

public enum ManpowerRequestKind
{
    ExtraGuards = 0,
    ScheduleChange = 1,
}

public enum ManpowerRequestStatus
{
    Pending = 0,
    Approved = 1,
    Declined = 2,
    Cancelled = 3,
}

/// <summary>A client asking for extra guards (an event, rush coverage) or for a change to a post's schedule.</summary>
public class ManpowerRequest : BaseEntity
{
    public Guid ClientId { get; set; }
    public Guid SiteId { get; set; }
    public ManpowerRequestKind Kind { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public TimeOnly? StartTime { get; set; }
    public TimeOnly? EndTime { get; set; }
    public int GuardsNeeded { get; set; }

    /// <summary>Schedule changes only: whether the change is permanent or only for the dates given.</summary>
    public bool Permanent { get; set; }

    public string Reason { get; set; } = string.Empty;
    public string? Details { get; set; }
    public ManpowerRequestStatus Status { get; set; }
    public string RaisedBy { get; set; } = string.Empty;
    public Guid RaisedByUserId { get; set; }
    public string? DecisionNote { get; set; }
    public string? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }

    /// <summary>Set when the scheduling system has picked up the approved request.</summary>
    public DateTime? DispatchedAt { get; set; }
}
