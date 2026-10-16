using Asp.Versioning;
using ClientPortal.Api.Security;
using ClientPortal.Core.Models;
using ClientPortal.Core.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClientPortal.Api.Controllers;

/// <summary>Client users manage their own company's users; agency staff manage any of the agency's clients (pass clientId).</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/users")]
[Authorize(AuthenticationSchemes = "Portal")]
public class UsersController(IClientUserService users, IActorAccessor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<UserDto>> List([FromQuery] Guid? clientId, CancellationToken ct) => await users.ListAsync(actor.Current, clientId, ct);

    /// <summary>Agency staff may send <c>hrisClient</c> instead of a portal <c>clientId</c>: the portal's copy of that HRIS client is made if it is missing.</summary>
    [HttpPost("invite")]
    public async Task<UserDto> Invite([FromQuery] Guid? clientId, InviteUserRequest request, CancellationToken ct) =>
        await users.InviteAsync(actor.Current, clientId, request, ct);

    [HttpPost("{id:guid}/resend-invite")]
    public async Task<IActionResult> Resend(Guid id, CancellationToken ct)
    {
        await users.ResendInviteAsync(actor.Current, id, ct);
        return Ok();
    }

    [HttpDelete("{id:guid}/invite")]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken ct)
    {
        await users.RevokeInviteAsync(actor.Current, id, ct);
        return Ok();
    }

    [HttpPut("{id:guid}/roles")]
    public async Task<UserDto> Roles(Guid id, AssignRolesRequest request, CancellationToken ct) => await users.AssignRolesAsync(actor.Current, id, request, ct);

    [HttpPut("{id:guid}/sites")]
    public async Task<UserDto> Sites(Guid id, AssignSitesRequest request, CancellationToken ct) => await users.AssignSitesAsync(actor.Current, id, request, ct);

    [HttpPut("{id:guid}/active")]
    public async Task<UserDto> Active(Guid id, SetActiveRequest request, CancellationToken ct) => await users.SetActiveAsync(actor.Current, id, request.Active, ct);

    [HttpPut("{id:guid}/admin")]
    public async Task<UserDto> Admin(Guid id, SetAdminRequest request, CancellationToken ct) => await users.SetClientAdminAsync(actor.Current, id, request.IsClientAdmin, ct);

    /// <summary>Removes someone who has accepted from the client (their Tenant Service membership ends; a pending invitation is revoked with <c>DELETE {id}/invite</c>).</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Remove(Guid id, CancellationToken ct)
    {
        await users.RemoveAsync(actor.Current, id, ct);
        return Ok();
    }

    [HttpPost("{id:guid}/reset-access")]
    public async Task<IActionResult> Reset(Guid id, CancellationToken ct)
    {
        await users.ResetAccessAsync(actor.Current, id, ct);
        return Ok();
    }
}

