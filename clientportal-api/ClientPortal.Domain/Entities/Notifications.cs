namespace ClientPortal.Domain.Entities;

/// <summary>
/// Something worth telling a client's users about (an invoice was issued, a notice went up, a dispute was answered). One row per event per
/// client, not per person: who may see it is <see cref="RequiredPermission"/>, and who has read it is <see cref="PortalNotificationRead"/>.
/// </summary>
public class PortalNotification : BaseEntity
{
    public Guid ClientId { get; set; }

    /// <summary>invoice.issued, notice.posted, dispute.updated...</summary>
    public string Type { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;
    public string? Body { get; set; }

    /// <summary>Where in the portal it leads ("/invoices/{id}").</summary>
    public string? Link { get; set; }

    /// <summary>Only people holding this permission see it; null means every user of the client.</summary>
    public string? RequiredPermission { get; set; }

    public Guid? EntityId { get; set; }
}

/// <summary>That one person (their portal id) has read one notification.</summary>
public class PortalNotificationRead : BaseEntity
{
    public Guid NotificationId { get; set; }
    public Guid UserId { get; set; }
    public DateTime ReadAt { get; set; }
}
