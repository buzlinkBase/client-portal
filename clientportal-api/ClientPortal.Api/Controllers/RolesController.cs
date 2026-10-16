using Asp.Versioning;
using ClientPortal.Api.Security;
using ClientPortal.Core.Models;
using ClientPortal.Core.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClientPortal.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/roles")]
[Authorize(AuthenticationSchemes = "Portal")]
public class RolesController(IClientRoleService roles, IActorAccessor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<RoleDto>> List([FromQuery] Guid? clientId, CancellationToken ct) => await roles.ListAsync(actor.Current, clientId, ct);

    /// <summary>Every permission, flagged with whether the caller may hand it out.</summary>
    [HttpGet("permissions")]
    public async Task<IReadOnlyList<PermissionInfo>> Catalog([FromQuery] Guid? clientId, CancellationToken ct) => await roles.CatalogAsync(actor.Current, clientId, ct);

    [HttpPost]
    public async Task<RoleDto> Create([FromQuery] Guid? clientId, RoleRequest request, CancellationToken ct) => await roles.CreateAsync(actor.Current, clientId, request, ct);

    [HttpPut("{id:guid}")]
    public async Task<RoleDto> Update(Guid id, [FromQuery] Guid? clientId, RoleRequest request, CancellationToken ct) =>
        await roles.UpdateAsync(actor.Current, clientId, id, request, ct);

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, [FromQuery] Guid? clientId, CancellationToken ct)
    {
        await roles.DeleteAsync(actor.Current, clientId, id, ct);
        return Ok();
    }
}

