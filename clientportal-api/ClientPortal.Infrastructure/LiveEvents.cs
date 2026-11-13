using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Security;
using ClientPortal.Infrastructure.Contracts;
using MassTransit;
using Onepunch.Common.Lib.DTO;

namespace ClientPortal.Infrastructure;

/// <summary>
/// With a message bus: announces to every API instance, so each one tells the browsers connected to it (a person's browser may be connected to
/// a different instance than the one that handled the change).
/// </summary>
public sealed class BusLiveEvents(IPublishEndpoint publisher) : ILiveEvents
{
    public Task ClientAccessChangedAsync(Guid clientId, string reason, CancellationToken ct = default) =>
        publisher.Publish(new ClientAccessChanged { ClientId = clientId, Reason = reason }, ct);

    public Task NotificationAddedAsync(Guid clientId, Guid notificationId, CancellationToken ct = default) =>
        publisher.Publish(new PortalNotificationAdded { ClientId = clientId, NotificationId = notificationId }, ct);

    public Task AttendanceUpdatedAsync(Guid clientId, CancellationToken ct = default) =>
        publisher.Publish(new PortalAttendanceUpdated { ClientId = clientId }, ct);
}

/// <summary>Without a bus (a single server in development): the same signals, delivered straight to this instance's browsers.</summary>
public sealed class DirectLiveEvents(ClientAccessCache cache, ILivePush push) : ILiveEvents
{
    public Task ClientAccessChangedAsync(Guid clientId, string reason, CancellationToken ct = default)
    {
        cache.InvalidateClient(clientId);
        return push.SendToClientAsync(clientId, LiveSignals.AccessChanged, new { clientId, reason }, ct);
    }

    public Task NotificationAddedAsync(Guid clientId, Guid notificationId, CancellationToken ct = default) =>
        push.SendToClientAsync(clientId, LiveSignals.Notification, new { id = notificationId }, ct);

    public Task AttendanceUpdatedAsync(Guid clientId, CancellationToken ct = default) =>
        push.SendToClientAsync(clientId, LiveSignals.Attendance, new { clientId }, ct);
}

/// <summary>
/// Heard by EVERY API instance (each binds its own temporary queue, see DependencyInjection), because each instance holds a different set of
/// browsers and its own remembered answers: it drops what it remembered, then tells its browsers. This takes over from the shared-queue consumer
/// of ClientMembershipChanged, which only one instance would ever have heard.
/// </summary>
public sealed class LivePushConsumer(ClientAccessCache cache, ILivePush push) :
    IConsumer<ClientMembershipChanged>,
    IConsumer<ClientAccessChanged>,
    IConsumer<PortalNotificationAdded>,
    IConsumer<PortalAttendanceUpdated>
{
    public Task Consume(ConsumeContext<PortalAttendanceUpdated> context) =>
        push.SendToClientAsync(context.Message.ClientId, LiveSignals.Attendance, new { clientId = context.Message.ClientId }, context.CancellationToken);

    public async Task Consume(ConsumeContext<ClientMembershipChanged> context)
    {
        var m = context.Message;
        cache.Invalidate(m.UserId, m.ClientEntityId);
        // Tenant Service's user id is the person's login (AuthApi account), which is what a browser's connection is tied to.
        await push.SendToUserAsync(m.UserId, LiveSignals.AccessChanged, new { clientId = m.ClientEntityId, reason = m.ChangeType }, context.CancellationToken);
    }

    public async Task Consume(ConsumeContext<ClientAccessChanged> context)
    {
        var m = context.Message;
        cache.InvalidateClient(m.ClientId);
        await push.SendToClientAsync(m.ClientId, LiveSignals.AccessChanged, new { clientId = m.ClientId, reason = m.Reason }, context.CancellationToken);
    }

    public Task Consume(ConsumeContext<PortalNotificationAdded> context) =>
        push.SendToClientAsync(context.Message.ClientId, LiveSignals.Notification, new { id = context.Message.NotificationId }, context.CancellationToken);
}
