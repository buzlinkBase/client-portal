using System.Security.Claims;
using Asp.Versioning;
using ClientPortal.Api.Security;
using ClientPortal.Core.Security;
using ClientPortal.Core.Services.Operations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClientPortal.Api.Controllers;

/// <summary>
/// The agency's name and logo, for the sign-in page and the top bar. The brand of an agency is not secret (it is what its clients see on
/// everything it sends them), so it is readable without signing in, by the agency's id. Rate limited like sign-in.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/branding")]
[Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("auth")]
public class BrandingController(IBrandingService branding) : ControllerBase
{
    /// <summary>The brand of the agency the signed-in person's client belongs to; 404 when HRIS has sent none.</summary>
    [HttpGet("current")]
    [Authorize(AuthenticationSchemes = "Portal")]
    public async Task<IActionResult> Current(CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClientClaims.Agency), out var agencyId))
            return NotFound();
        var dto = await branding.GetAsync(agencyId, ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    [HttpGet("{agencyId:guid}")]
    [AllowAnonymous]
    public async Task<IActionResult> Get(Guid agencyId, CancellationToken ct)
    {
        var dto = await branding.GetAsync(agencyId, ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    [HttpGet("{agencyId:guid}/logo")]
    [AllowAnonymous]
    public async Task<IActionResult> Logo(Guid agencyId, CancellationToken ct)
    {
        var logo = await branding.GetLogoAsync(agencyId, ct);
        if (logo is null)
            return NotFound();
        Response.Headers.CacheControl = "public, max-age=300";
        return File(logo.Content, logo.ContentType);
    }
}
