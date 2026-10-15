using Asp.Versioning;
using ClientPortal.Api.Security;
using ClientPortal.Core.Models;
using ClientPortal.Core.Services;
using ClientPortal.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClientPortal.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/auth")]
[AllowAnonymous]
[Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("auth")]
public class AuthController(IClientAuthService auth) : ControllerBase
{
    private string? Ip => HttpContext.Connection.RemoteIpAddress?.ToString();

    [HttpPost("login")]
    public async Task<AuthResult> Login(LoginRequest request, CancellationToken ct) => await auth.LoginAsync(request, Ip, ct);

    /// <summary>What the accept-invitation page shows before asking for anything. 404 for a link that doesn't exist.</summary>
    [HttpGet("invite-preview")]
    public async Task<IActionResult> InvitePreview([FromQuery] string? token, CancellationToken ct)
    {
        var preview = await auth.PreviewInviteAsync(token, ct);
        return preview is null ? NotFound() : Ok(preview);
    }

    [HttpPost("accept-invite")]
    public async Task<AuthResult> AcceptInvite(AcceptInviteRequest request, CancellationToken ct) => await auth.AcceptInviteAsync(request, Ip, ct);

    [HttpPost("forgot-password")]
    public async Task<IActionResult> Forgot(ForgotPasswordRequest request, CancellationToken ct)
    {
        await auth.ForgotPasswordAsync(request, ct);
        return Ok();
    }

    [HttpPost("reset-password")]
    public async Task<IActionResult> Reset(ResetPasswordRequest request, CancellationToken ct)
    {
        await auth.ResetPasswordAsync(request, ct);
        return Ok();
    }

    [HttpPost("refresh")]
    public async Task<AuthResult> Refresh(RefreshRequest request, CancellationToken ct) => await auth.RefreshAsync(request, ct);

    [HttpPost("logout")]
    public async Task<IActionResult> Logout(RefreshRequest request, CancellationToken ct)
    {
        await auth.LogoutAsync(request, ct);
        return Ok();
    }
}

/// <summary>Client users manage their own company's users; agency staff manage any of the agency's clients (pass clientId).</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/users")]
[Authorize(AuthenticationSchemes = "Portal")]
public class UsersController(IClientUserService users, IActorAccessor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<UserDto>> List([FromQuery] Guid? clientId, CancellationToken ct) => await users.ListAsync(actor.Current, clientId, ct);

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

    [HttpPost("{id:guid}/reset-access")]
    public async Task<IActionResult> Reset(Guid id, CancellationToken ct)
    {
        await users.ResetAccessAsync(actor.Current, id, ct);
        return Ok();
    }
}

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

/// <summary>
/// The one-time move of access (users, custom roles, waiting invitations) from the portal's old tables to Tenant Service. Agency staff only.
/// A dry run is the default: nothing is sent anywhere unless <c>dryRun=false</c> is asked for.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/migration/access")]
[Authorize(AuthenticationSchemes = "Portal")]
public class AccessMigrationController(IAccessMigrationService migration, IActorAccessor actor) : ControllerBase
{
    [HttpPost]
    public async Task<MigrationReport> Migrate([FromQuery] Guid? clientId, [FromQuery] bool dryRun = true, CancellationToken ct = default) =>
        await migration.MigrateAsync(actor.Current, clientId, dryRun, ct);

    /// <summary>Compares what everyone could do under the old tables with what Tenant Service now says. Changes nothing.</summary>
    [HttpGet("verify")]
    public async Task<MigrationReport> Verify([FromQuery] Guid? clientId, CancellationToken ct) =>
        await migration.VerifyAsync(actor.Current, clientId, ct);
}

/// <summary>Agency-side administration of client companies (HRIS Billing Manager).</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/clients")]
[Authorize(AuthenticationSchemes = "Portal")]
public class ClientsController(IAgencyClientService clients, IActorAccessor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<ClientDto>> List(CancellationToken ct) => await clients.ListAsync(actor.Current, ct);

    [HttpPost]
    public async Task<ClientDto> Create(CreateClientRequest request, CancellationToken ct) => await clients.CreateAsync(actor.Current, request, ct);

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

