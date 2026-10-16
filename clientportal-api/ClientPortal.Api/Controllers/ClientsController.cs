using Asp.Versioning;
using ClientPortal.Api.Security;
using ClientPortal.Core.Models;
using ClientPortal.Core.Services;
using ClientPortal.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClientPortal.Api.Controllers;

/// <summary>Agency-side administration of client companies (HRIS Billing Manager).</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/clients")]
[Authorize(AuthenticationSchemes = "Portal")]
public class ClientsController(IAgencyClientService clients, IActorAccessor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<ClientDto>> List(CancellationToken ct) => await clients.ListAsync(actor.Current, ct);

    [HttpPut("{id:guid}/active")]
    public async Task<ClientDto> Active(Guid id, SetActiveRequest request, CancellationToken ct) => await clients.SetActiveAsync(actor.Current, id, request.Active, ct);

    [HttpGet("{id:guid}/modules")]
    public async Task<IReadOnlyDictionary<PortalModule, bool>> Modules(Guid id, CancellationToken ct) => await clients.GetModulesAsync(actor.Current, id, ct);

    [HttpPut("{id:guid}/modules")]
    public async Task<IReadOnlyDictionary<PortalModule, bool>> SetModules(Guid id, SetModulesRequest request, CancellationToken ct) =>
        await clients.SetModulesAsync(actor.Current, id, request, ct);

    [HttpPost("{id:guid}/sites")]
    public async Task<SiteDto> AddSite(Guid id, SiteRequest request, CancellationToken ct) => await clients.AddSiteAsync(actor.Current, id, request, ct);
}

