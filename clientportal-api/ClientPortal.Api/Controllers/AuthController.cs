using Asp.Versioning;
using ClientPortal.Core.Models;
using ClientPortal.Core.Services;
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

