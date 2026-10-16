using Asp.Versioning;
using ClientPortal.Api.Security;
using ClientPortal.Core.Models;
using ClientPortal.Core.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClientPortal.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/sites")]
[Authorize(AuthenticationSchemes = "Portal")]
public class SitesController(IAgencyClientService clients, IActorAccessor actor) : ControllerBase
{
    /// <summary>Client admins see all of their sites; other client users see only the ones assigned to them.</summary>
    [HttpGet]
    public async Task<IReadOnlyList<SiteDto>> List([FromQuery] Guid? clientId, CancellationToken ct) => await clients.ListSitesAsync(actor.Current, clientId, ct);
}

