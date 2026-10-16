using ClientPortal.Api.Security;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace ClientPortal.Api.Infrastructure;

/// <summary>The groups a connection belongs to, worked out from who it is, never from anything the browser asks for.</summary>
public static class LiveGroups
{
    public static string User(Guid accountId) => $"user:{accountId}";
    public static string Client(Guid clientId) => $"client:{clientId}";
}

/// <summary>
/// The browser's live line to the portal: it only listens. Signals say "something changed, ask again" (see <see cref="LiveSignals"/>); the
/// data itself always comes from the API, which checks what the person may see at that moment. Nothing can be sent TO the hub, and a connection
/// can't join any group but its own person and client.
/// </summary>
[Authorize(AuthenticationSchemes = HubTicketDefaults.Scheme)]
public sealed class PortalHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        var user = Context.User;
        if (Guid.TryParse(user?.FindFirst(ClientClaims.Account)?.Value, out var account))
            await Groups.AddToGroupAsync(Context.ConnectionId, LiveGroups.User(account));
        if (Guid.TryParse(user?.FindFirst(ClientClaims.Client)?.Value, out var client))
            await Groups.AddToGroupAsync(Context.ConnectionId, LiveGroups.Client(client));
        await base.OnConnectedAsync();
    }
}

/// <summary>Delivers a signal to the browsers connected to this instance.</summary>
public sealed class HubLivePush(IHubContext<PortalHub> hub) : ILivePush
{
    public Task SendToUserAsync(Guid accountId, string method, object payload, CancellationToken ct = default) =>
        hub.Clients.Group(LiveGroups.User(accountId)).SendAsync(method, payload, ct);

    public Task SendToClientAsync(Guid clientId, string method, object payload, CancellationToken ct = default) =>
        hub.Clients.Group(LiveGroups.Client(clientId)).SendAsync(method, payload, ct);
}
