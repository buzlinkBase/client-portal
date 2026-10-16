using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Security;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClientPortal.Core.Services;

public interface INotificationMaintenance
{
    /// <summary>Announces notices that have gone live since they were posted (they were scheduled for later). Returns how many notifications were made.</summary>
    Task<int> AnnounceDueNoticesAsync(CancellationToken ct = default);

    /// <summary>Deletes notifications older than the retention period, with the records of who read them. Returns how many were deleted.</summary>
    Task<int> PurgeOldAsync(CancellationToken ct = default);
}

/// <summary>
/// The housekeeping the bell needs that no request triggers: a notice scheduled for later is announced when its time comes, and old
/// notifications are cleared out. Safe to run as often as wanted and on several servers: nothing is announced twice for the same notice and client
/// (the check is for an existing notification), at worst two servers racing on the very same minute make one extra.
/// </summary>
public sealed class NotificationMaintenance(IPortalDb db, INotificationService notifications, IOptions<PortalSettings> options, TimeProvider clock) : INotificationMaintenance
{
    private const string NoticeType = "notice.posted";

    // A notice that went live longer ago than this is not news any more (the server may have been off), so it is not announced late.
    private static readonly TimeSpan NoticeFreshness = TimeSpan.FromDays(7);
    private const int PurgeBatch = 500;

    public async Task<int> AnnounceDueNoticesAsync(CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var since = now - NoticeFreshness;
        var due = await db.Notices
            .Where(n => n.PublishAt <= now && n.PublishAt > since && (n.ExpiresAt == null || n.ExpiresAt > now))
            .ToListAsync(ct);

        var made = 0;
        foreach (var notice in due)
        {
            var clients = notice.ClientId is { } one
                ? [one]
                : await db.Clients.Where(c => c.AgencyId == notice.AgencyId && c.IsActive).Select(c => c.Id).ToListAsync(ct);
            var already = (await db.Notifications.Where(n => n.EntityId == notice.Id && n.Type == NoticeType).Select(n => n.ClientId).ToListAsync(ct)).ToHashSet();

            foreach (var clientId in clients.Where(c => !already.Contains(c)))
            {
                await notifications.NotifyClientAsync(notice.AgencyId, clientId, NoticeType, notice.Title, null, "/notices", Permissions.NoticesView, notice.Id, ct);
                made++;
            }
        }
        return made;
    }

    public async Task<int> PurgeOldAsync(CancellationToken ct = default)
    {
        var cutoff = clock.GetUtcNow().UtcDateTime - TimeSpan.FromDays(Math.Max(1, options.Value.NotificationRetentionDays));
        var deleted = 0;
        while (true)
        {
            var batch = await db.Notifications.Where(n => n.CreatedAt < cutoff).OrderBy(n => n.CreatedAt).Take(PurgeBatch).ToListAsync(ct);
            if (batch.Count == 0)
                return deleted;

            var ids = batch.Select(n => n.Id).ToList();
            db.NotificationReads.RemoveRange(await db.NotificationReads.Where(r => ids.Contains(r.NotificationId)).ToListAsync(ct));
            db.Notifications.RemoveRange(batch);
            await db.SaveChangesAsync(ct);
            deleted += batch.Count;
        }
    }
}
