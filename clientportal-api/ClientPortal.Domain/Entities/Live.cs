namespace ClientPortal.Domain.Entities;

/// <summary>
/// A clock punch as it happened, for live monitoring only (billing still comes from verified time logs). <see cref="At"/> is local
/// (Philippine) time. <see cref="PostId"/> is null when the source could not tell the post; the punch then counts for its site.
/// Kept for <see cref="RetentionDays"/> days.
/// </summary>
public class LivePunch : BaseEntity
{
    public const int RetentionDays = 90;

    public Guid ClientId { get; set; }
    public Guid SiteId { get; set; }
    public Guid? PostId { get; set; }
    public Guid GuardId { get; set; }
    public DateTime At { get; set; }

    /// <summary>How it was taken: Device, Mobile, Upload, Manual or Other.</summary>
    public string Source { get; set; } = string.Empty;

    public string? Device { get; set; }

    /// <summary>The system that sent it ("HRIS") and its own id for the punch; (AgencyId, SourceName, ExternalId) is unique.</summary>
    public string SourceName { get; set; } = string.Empty;

    public string ExternalId { get; set; } = string.Empty;
}

/// <summary>Who is deployed to a post and in what role, from when to when, as the source plans it (the live "expected" side).</summary>
public class PostAssignment : BaseEntity
{
    public Guid ClientId { get; set; }
    public Guid SiteId { get; set; }
    public Guid PostId { get; set; }
    public Guid GuardId { get; set; }

    /// <summary>Regular, Reliever or Augmentation.</summary>
    public string Role { get; set; } = "Regular";

    public DateOnly From { get; set; }
    public DateOnly? To { get; set; }
    public string? EventTag { get; set; }
    public string SourceName { get; set; } = string.Empty;
}
