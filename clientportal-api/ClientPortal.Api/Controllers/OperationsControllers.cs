using Asp.Versioning;
using ClientPortal.Api.Security;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Services.Operations;
using ClientPortal.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace ClientPortal.Api.Controllers;

public class UploadVaultForm
{
    public Guid GuardId { get; set; }
    public GuardDocumentKind Kind { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Number { get; set; }
    public DateOnly? IssuedOn { get; set; }
    public DateOnly? ExpiresOn { get; set; }
    public IFormFile? File { get; set; }
}

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/vault")]
[Authorize(AuthenticationSchemes = "Portal")]
public class VaultController(IVaultService vault, IVaultAlertService alerts, IActorAccessor actor, IOptions<PortalSettings> settings) : ControllerBase
{
    [HttpGet("alert-settings")]
    public async Task<VaultAlertSettingsDto> AlertSettings(CancellationToken ct) => await alerts.GetAsync(actor.Operations, ct);

    [HttpPut("alert-settings")]
    public async Task<VaultAlertSettingsDto> SaveAlertSettings(VaultAlertSettingsDto request, CancellationToken ct) => await alerts.SaveAsync(actor.Operations, request, ct);

    [HttpGet("guards")]
    public async Task<IReadOnlyList<GuardVaultRow>> Guards([FromQuery] Guid? clientId, CancellationToken ct) => await vault.GuardsAsync(actor.Operations, clientId, ct);

    [HttpGet("documents")]
    public async Task<IReadOnlyList<GuardDocumentDto>> Documents([FromQuery] Guid? clientId, [FromQuery] Guid? guardId, CancellationToken ct) =>
        await vault.ListAsync(actor.Operations, clientId, guardId, ct);

    [HttpGet("expiring")]
    public async Task<IReadOnlyList<GuardDocumentDto>> Expiring([FromQuery] Guid? clientId, [FromQuery] int withinDays = 60, CancellationToken ct = default) =>
        await vault.ExpiringAsync(actor.Operations, clientId, withinDays, ct);

    [HttpPost("documents")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<GuardDocumentDto> Upload([FromForm] UploadVaultForm form, CancellationToken ct) =>
        await vault.UploadAsync(actor.Operations, new UploadGuardDocumentRequest(form.GuardId, form.Kind, form.Title, form.Number, form.IssuedOn, form.ExpiresOn),
            await form.File.ToUploadAsync(settings.Value.MaxUploadBytes, ct), ct);

    [HttpDelete("documents/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await vault.DeleteAsync(actor.Operations, id, ct);
        return Ok();
    }

    [HttpGet("documents/{id:guid}/file")]
    public async Task<IActionResult> File(Guid id, CancellationToken ct)
    {
        var (content, name, type) = await vault.OpenFileAsync(actor.Operations, id, ct);
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(content, type, name);
    }
}

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/notices")]
[Authorize(AuthenticationSchemes = "Portal")]
public class NoticesController(INoticeService notices, IActorAccessor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<NoticeDto>> List(CancellationToken ct) => await notices.ListAsync(actor.Operations, ct);

    [HttpPost]
    public async Task<NoticeDto> Create(NoticeRequest request, CancellationToken ct) => await notices.CreateAsync(actor.Operations, request, ct);

    [HttpPut("{id:guid}")]
    public async Task<NoticeDto> Update(Guid id, NoticeRequest request, CancellationToken ct) => await notices.UpdateAsync(actor.Operations, id, request, ct);

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await notices.DeleteAsync(actor.Operations, id, ct);
        return Ok();
    }
}

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/ratings")]
[Authorize(AuthenticationSchemes = "Portal")]
public class RatingsController(IRatingService ratings, IActorAccessor actor) : ControllerBase
{
    [HttpPost]
    public async Task<RatingDto> Submit(SubmitRatingRequest request, CancellationToken ct) => await ratings.SubmitAsync(actor.Operations, request, ct);

    [HttpGet("mine")]
    public async Task<IReadOnlyList<RatingDto>> Mine(CancellationToken ct) => await ratings.MineAsync(actor.Operations, ct);

    [HttpGet("scorecard")]
    public async Task<Scorecard> Scorecard([FromQuery] Guid? clientId, [FromQuery] string? from, [FromQuery] string? to, CancellationToken ct) =>
        await ratings.ScorecardAsync(actor.Operations, clientId, from, to, ct);
}

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/manpower")]
[Authorize(AuthenticationSchemes = "Portal")]
public class ManpowerController(IManpowerService manpower, IActorAccessor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<ManpowerRequestDto>> List([FromQuery] Guid? clientId, [FromQuery] ManpowerRequestStatus? status, CancellationToken ct) =>
        await manpower.ListAsync(actor.Operations, clientId, status, ct);

    [HttpPost]
    public async Task<ManpowerRequestDto> Create(CreateManpowerRequest request, CancellationToken ct) => await manpower.CreateAsync(actor.Operations, request, ct);

    [HttpPost("{id:guid}/cancel")]
    public async Task<ManpowerRequestDto> Cancel(Guid id, CancellationToken ct) => await manpower.CancelAsync(actor.Operations, id, ct);

    [HttpPost("{id:guid}/dispatch")]
    public async Task<ManpowerRequestDto> Dispatch(Guid id, CancellationToken ct) => await manpower.DispatchAsync(actor.Operations, id, ct);

    [HttpPost("{id:guid}/decide")]
    public async Task<ManpowerRequestDto> Decide(Guid id, DecideManpowerRequest request, CancellationToken ct) => await manpower.DecideAsync(actor.Operations, id, request, ct);
}

