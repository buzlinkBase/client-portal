using ClientPortal.Core.Abstractions;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services;

public sealed record NotificationDto(Guid Id, string Type, string Title, string? Body, string? Link, DateTime CreatedAt, bool Read);

public sealed record NotificationListDto(int Unread, IReadOnlyList<NotificationDto> Items);

public sealed record MarkReadRequest(IReadOnlyList<Guid>? Ids);

public interface INotificationService
{
    /// <summary>
    /// Records something for a client's users and tells the browsers that have the portal open. Saves what the caller has already changed
    /// along with it; a failure to deliver the live signal never fails the caller, because the notification is in the list either way.
    /// </summary>
    Task NotifyClientAsync(
        Guid agencyId, Guid clientId, string type, string title, string? body, string? link, string? requiredPermission, Guid? entityId, CancellationToken ct = default);

    Task<NotificationListDto> ListAsync(Actor actor, int take, CancellationToken ct = default);

    /// <summary>Marks the given notifications (or, with none given, every visible one) as read by the caller.</summary>
    Task MarkReadAsync(Actor actor, IReadOnlyList<Guid>? ids, CancellationToken ct = default);
}

/// <summary>
/// The bell in the client portal. A notification belongs to a client and is shown to the people of that client who hold the permission it needs;
/// reading is per person. Only client users have a bell (agency staff work in the HRIS).
/// </summary>
public sealed class NotificationService(IPortalDb db, ILiveEvents live, TimeProvider clock) : INotificationService
{
    // Recent history is all the bell shows; older rows are not worth loading to be filtered.
    private const int Window = 200;

    public async Task NotifyClientAsync(
        Guid agencyId, Guid clientId, string type, string title, string? body, string? link, string? requiredPermission, Guid? entityId, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var row = new PortalNotification
        {
            AgencyId = agencyId, ClientId = clientId, Type = type, Title = Clip(title, 200)!, Body = Clip(body, 1000), Link = Clip(link, 300),
            RequiredPermission = requiredPermission, EntityId = entityId, CreatedAt = now, UpdatedAt = now,
        };
        db.Notifications.Add(row);
        await db.SaveChangesAsync(ct);

        try
        {
            await live.NotificationAddedAsync(clientId, row.Id, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Saved; whoever has the portal open sees it on their next refresh instead of at once.
        }
    }

    public async Task<NotificationListDto> ListAsync(Actor actor, int take, CancellationToken ct = default)
    {
        var (clientId, userId) = Recipient(actor);
        var visible = await VisibleAsync(actor, clientId, ct);
        var readIds = await ReadIdsAsync(userId, visible.Select(n => n.Id).ToList(), ct);

        var items = visible.Take(Math.Clamp(take, 1, 100))
            .Select(n => new NotificationDto(n.Id, n.Type, n.Title, n.Body, n.Link, n.CreatedAt, readIds.Contains(n.Id)))
            .ToList();
        return new NotificationListDto(visible.Count(n => !readIds.Contains(n.Id)), items);
    }

    public async Task MarkReadAsync(Actor actor, IReadOnlyList<Guid>? ids, CancellationToken ct = default)
    {
        var (clientId, userId) = Recipient(actor);
        var visible = (await VisibleAsync(actor, clientId, ct)).Select(n => n.Id).ToList();
        var wanted = ids is null ? visible : visible.Intersect(ids).ToList();
        var already = await ReadIdsAsync(userId, wanted, ct);

        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var id in wanted.Where(id => !already.Contains(id)))
            db.NotificationReads.Add(new PortalNotificationRead { AgencyId = actor.AgencyId, NotificationId = id, UserId = userId, ReadAt = now, CreatedAt = now, UpdatedAt = now });
        await db.SaveChangesAsync(ct);
    }

    private static (Guid ClientId, Guid UserId) Recipient(Actor actor)
    {
        if (actor.IsAgency || actor.ClientId is not { } clientId || actor.UserId is not { } userId)
            throw new PortalException("Forbidden.", 403);
        return (clientId, userId);
    }

    /// <summary>The client's recent notifications this person may see, newest first.</summary>
    private async Task<List<PortalNotification>> VisibleAsync(Actor actor, Guid clientId, CancellationToken ct)
    {
        var recent = await db.Notifications.Where(n => n.AgencyId == actor.AgencyId && n.ClientId == clientId)
            .OrderByDescending(n => n.CreatedAt).Take(Window).ToListAsync(ct);
        return recent.Where(n => n.RequiredPermission is null || actor.Has(n.RequiredPermission)).ToList();
    }

    private async Task<HashSet<Guid>> ReadIdsAsync(Guid userId, List<Guid> ids, CancellationToken ct) =>
        ids.Count == 0
            ? []
            : (await db.NotificationReads.Where(r => r.UserId == userId && ids.Contains(r.NotificationId)).Select(r => r.NotificationId).ToListAsync(ct)).ToHashSet();

    private static string? Clip(string? value, int max) => value is null ? null : value.Length <= max ? value : value[..max];
}
