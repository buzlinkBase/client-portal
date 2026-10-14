using ClientPortal.Core.Abstractions;
using ClientPortal.Domain.Entities;

namespace ClientPortal.Core.Services;

public interface IActivityRecorder
{
    /// <summary>Queues an activity row on the current unit of work; the caller's SaveChanges commits it.</summary>
    void Record(Guid agencyId, Guid clientId, Guid? userId, string action, string? entity = null, string? detail = null, string? ip = null, Guid? entityId = null, string? actorName = null);
}

public sealed class ActivityRecorder(IPortalDb db, TimeProvider clock) : IActivityRecorder
{
    public void Record(Guid agencyId, Guid clientId, Guid? userId, string action, string? entity = null, string? detail = null, string? ip = null, Guid? entityId = null, string? actorName = null)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        db.Activity.Add(new ActivityLog
        {
            AgencyId = agencyId,
            ClientId = clientId,
            UserId = userId,
            Action = action,
            Entity = entity,
            EntityId = entityId,
            ActorName = actorName,
            Detail = detail,
            Ip = ip,
            At = now,
            CreatedAt = now,
            UpdatedAt = now,
        });
    }
}

