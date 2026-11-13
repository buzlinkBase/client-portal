namespace ClientPortal.Core.Abstractions;

/// <summary>
/// What just happened that open browsers should hear about. Raised by the services; every API instance hears it (over the message bus when
/// there is one) and tells the browsers connected to it. Carries signals only, never data: a browser that hears one asks the API what changed.
/// </summary>
public interface ILiveEvents
{
    /// <summary>A client was switched on or off, so everyone in it may have gained or lost access.</summary>
    Task ClientAccessChangedAsync(Guid clientId, string reason, CancellationToken ct = default);

    /// <summary>A notification was added for a client.</summary>
    Task NotificationAddedAsync(Guid clientId, Guid notificationId, CancellationToken ct = default);

    /// <summary>New punches or planned manning arrived for a client: its live dashboard is out of date.</summary>
    Task AttendanceUpdatedAsync(Guid clientId, CancellationToken ct = default);
}

/// <summary>Pushes a signal to the browsers connected to THIS instance (the hub lives in the API project).</summary>
public interface ILivePush
{
    Task SendToUserAsync(Guid accountId, string method, object payload, CancellationToken ct = default);
    Task SendToClientAsync(Guid clientId, string method, object payload, CancellationToken ct = default);
}

/// <summary>Used where nobody is connected (tests, a host without the hub): the signals go nowhere.</summary>
public sealed class NullLiveEvents : ILiveEvents
{
    public Task ClientAccessChangedAsync(Guid clientId, string reason, CancellationToken ct = default) => Task.CompletedTask;
    public Task NotificationAddedAsync(Guid clientId, Guid notificationId, CancellationToken ct = default) => Task.CompletedTask;
    public Task AttendanceUpdatedAsync(Guid clientId, CancellationToken ct = default) => Task.CompletedTask;
}

public sealed class NullLivePush : ILivePush
{
    public Task SendToUserAsync(Guid accountId, string method, object payload, CancellationToken ct = default) => Task.CompletedTask;
    public Task SendToClientAsync(Guid clientId, string method, object payload, CancellationToken ct = default) => Task.CompletedTask;
}

/// <summary>The names of the signals the browser listens for.</summary>
public static class LiveSignals
{
    /// <summary>What the person may do changed: ask the server again (it may now refuse them).</summary>
    public const string AccessChanged = "AccessChanged";

    /// <summary>A new notification exists: refresh the list.</summary>
    public const string Notification = "Notification";

    /// <summary>Punches or manning changed: refresh the live dashboard.</summary>
    public const string Attendance = "AttendanceUpdated";
}
