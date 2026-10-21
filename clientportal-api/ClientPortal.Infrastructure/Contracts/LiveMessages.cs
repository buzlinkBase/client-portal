namespace ClientPortal.Infrastructure.Contracts;

// The portal's own messages: it publishes and consumes them itself, so unlike ClientChanged / ClientMembershipChanged they are not shared with
// another service. They carry only what changed, never the data.

/// <summary>A client was switched on or off, so everyone in it may have gained or lost access.</summary>
public record ClientAccessChanged
{
    public Guid ClientId { get; set; }
    public string Reason { get; set; } = string.Empty;
}

/// <summary>A notification was added for a client; browsers with that client open refresh their bell.</summary>
public record PortalNotificationAdded
{
    public Guid ClientId { get; set; }
    public Guid NotificationId { get; set; }
}

/// <summary>New punches or manning arrived for a client; browsers with its live dashboard open refresh it.</summary>
public record PortalAttendanceUpdated
{
    public Guid ClientId { get; set; }
}
