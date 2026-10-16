using Asp.Versioning;
using ClientPortal.Api.Security;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClientPortal.Api.Controllers;

public sealed record HubTicketDto(string Ticket, int ExpiresInSeconds);

/// <summary>The client portal's bell, and the ticket a browser needs to open its live line (see <see cref="IHubTickets"/>).</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/notifications")]
[Authorize(AuthenticationSchemes = "Portal")]
public class NotificationsController(INotificationService notifications, IHubTickets tickets, IActorAccessor actor) : ControllerBase
{
    [HttpGet]
    public async Task<NotificationListDto> List([FromQuery] int take = 30, CancellationToken ct = default) =>
        await notifications.ListAsync(actor.Current, take, ct);

    [HttpPost("read")]
    public async Task<IActionResult> MarkRead(MarkReadRequest request, CancellationToken ct)
    {
        await notifications.MarkReadAsync(actor.Current, request.Ids, ct);
        return Ok();
    }

    /// <summary>A short-lived ticket for the signed-in client user's browser to open the live hub connection with.</summary>
    [HttpPost("hub-ticket")]
    public HubTicketDto HubTicket()
    {
        var who = actor.Current;
        if (who.IsAgency || who.ClientId is not { } clientId)
            throw new PortalException("Forbidden.", 403);
        return new HubTicketDto(tickets.Issue(new HubIdentity(who.Account, clientId, who.AgencyId)), tickets.LifetimeSeconds);
    }
}
