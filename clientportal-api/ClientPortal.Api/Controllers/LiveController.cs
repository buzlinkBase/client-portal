using Asp.Versioning;
using ClientPortal.Api.Security;
using ClientPortal.Core.Services.Live;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClientPortal.Api.Controllers;

/// <summary>Live attendance: what is happening on the posts right now, recent trends, and (for the agency) every client at once.</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/live")]
[Authorize(AuthenticationSchemes = "Portal")]
public class LiveController(ILiveDashboardService live, IActorAccessor actor) : ControllerBase
{
    [HttpGet("today")]
    public async Task<LiveTodayDto> Today([FromQuery] Guid? clientId, [FromQuery] Guid? siteId, [FromQuery] Guid? postId, CancellationToken ct) =>
        await live.TodayAsync(actor.Current, new LiveQuery(clientId, siteId, postId), ct);

    [HttpGet("trends")]
    public async Task<LiveTrendsDto> Trends([FromQuery] Guid? clientId, [FromQuery] Guid? siteId, [FromQuery] int days = 30, CancellationToken ct = default) =>
        await live.TrendsAsync(actor.Current, new LiveQuery(clientId, siteId, null), days, ct);

    [HttpGet("agency")]
    public async Task<AgencyLiveDto> Agency(CancellationToken ct) => await live.AgencyAsync(actor.Current, ct);

    [HttpGet("alert-settings")]
    public async Task<CoverageAlertSettingsDto> AlertSettings(CancellationToken ct) => await live.GetAlertSettingsAsync(actor.Current, ct);

    [HttpPut("alert-settings")]
    public async Task<CoverageAlertSettingsDto> SaveAlertSettings(CoverageAlertSettingsDto request, CancellationToken ct) =>
        await live.SaveAlertSettingsAsync(actor.Current, request, ct);
}
