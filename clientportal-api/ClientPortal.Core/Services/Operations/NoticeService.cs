using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Core.Services.Billing;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services.Operations;

public interface INoticeService
{
    Task<IReadOnlyList<NoticeDto>> ListAsync(Actor actor, CancellationToken ct = default);
    Task<NoticeDto> CreateAsync(Actor actor, NoticeRequest request, CancellationToken ct = default);
    Task<NoticeDto> UpdateAsync(Actor actor, Guid id, NoticeRequest request, CancellationToken ct = default);
    Task DeleteAsync(Actor actor, Guid id, CancellationToken ct = default);
}

/// <summary>The notice board: announcements from the agency to all of its clients, or to one. A client sees only notices that are live.</summary>
public sealed class NoticeService(IPortalDb db, IActivityRecorder activity, TimeProvider clock, INotificationService? notifications = null) : INoticeService
{
    public async Task<IReadOnlyList<NoticeDto>> ListAsync(Actor actor, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var q = db.Notices.Where(n => n.AgencyId == actor.AgencyId);
        if (actor.IsAgency)
            BillingGuard.RequireAgency(actor, AgencyPermissions.OperationsView);
        else
        {
            await OpsAccess.RequireClientAsync(db, actor, Permissions.NoticesView, PortalModule.NoticeBoard, ct);
            q = q.Where(n => (n.ClientId == null || n.ClientId == actor.ClientId) && n.PublishAt <= now && (n.ExpiresAt == null || n.ExpiresAt > now));
        }

        var rows = await q.OrderByDescending(n => n.Pinned).ThenByDescending(n => n.PublishAt).Take(200).ToListAsync(ct);
        return rows.Select(n => Map(n, now)).ToList();
    }

    public async Task<NoticeDto> CreateAsync(Actor actor, NoticeRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.OperationsManage);
        var now = clock.GetUtcNow().UtcDateTime;
        var notice = new Notice { AgencyId = actor.AgencyId, CreatedAt = now, CreatedBy = actor.Name };
        await ApplyAsync(actor, notice, request, now, ct);
        db.Notices.Add(notice);
        activity.Record(actor.AgencyId, notice.ClientId ?? Guid.Empty, actor.UserId, "notice.posted", "notice", notice.Title, entityId: notice.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);

        // A notice that is live now reaches the bell at once; one scheduled for later is announced by NotificationMaintenance when its time comes.
        if (notifications is not null && notice.PublishAt <= now)
        {
            var clients = notice.ClientId is { } one
                ? [one]
                : await db.Clients.Where(c => c.AgencyId == actor.AgencyId && c.IsActive).Select(c => c.Id).ToListAsync(ct);
            foreach (var clientId in clients)
                await notifications.NotifyClientAsync(actor.AgencyId, clientId, "notice.posted", notice.Title, null, "/notices", Permissions.NoticesView, notice.Id, ct);
        }
        return Map(notice, now);
    }

    public async Task<NoticeDto> UpdateAsync(Actor actor, Guid id, NoticeRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.OperationsManage);
        var notice = await db.Notices.FirstOrDefaultAsync(n => n.Id == id && n.AgencyId == actor.AgencyId, ct) ?? throw new PortalException("Notice not found.", 404);
        var now = clock.GetUtcNow().UtcDateTime;
        await ApplyAsync(actor, notice, request, now, ct);
        await db.SaveChangesAsync(ct);
        return Map(notice, now);
    }

    public async Task DeleteAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.OperationsManage);
        var notice = await db.Notices.FirstOrDefaultAsync(n => n.Id == id && n.AgencyId == actor.AgencyId, ct) ?? throw new PortalException("Notice not found.", 404);
        db.Notices.Remove(notice);
        await db.SaveChangesAsync(ct);
    }

    private async Task ApplyAsync(Actor actor, Notice notice, NoticeRequest request, DateTime now, CancellationToken ct)
    {
        var title = (request.Title ?? string.Empty).Trim();
        var body = (request.Body ?? string.Empty).Trim();
        if (title.Length is 0 or > 200)
            throw new PortalException("Give the notice a title of up to 200 characters.");
        if (body.Length is 0 or > 8000)
            throw new PortalException("Write the notice, up to 8000 characters.");
        var publishAt = request.PublishAt ?? now;
        if (request.ExpiresAt is { } expires && expires <= publishAt)
            throw new PortalException("The notice must end after it starts.");
        if (request.ClientId is { } clientId && !await db.Clients.AnyAsync(c => c.Id == clientId && c.AgencyId == actor.AgencyId, ct))
            throw new PortalException("Client not found.", 404);

        notice.ClientId = request.ClientId;
        notice.Title = title;
        notice.Body = body;
        notice.Pinned = request.Pinned;
        notice.PublishAt = publishAt;
        notice.ExpiresAt = request.ExpiresAt;
        notice.UpdatedAt = now;
    }

    private static NoticeDto Map(Notice n, DateTime now) => new(n.Id, n.ClientId, n.Title, n.Body, n.Pinned, n.PublishAt, n.ExpiresAt, n.CreatedBy,
        n.PublishAt > now ? "Scheduled" : n.ExpiresAt is { } e && e <= now ? "Expired" : "Live");
}
