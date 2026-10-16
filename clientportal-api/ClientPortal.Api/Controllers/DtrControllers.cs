using System.Text;
using Asp.Versioning;
using ClientPortal.Api.Security;
using ClientPortal.Core.Models;
using ClientPortal.Core.Services.Dtr;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClientPortal.Api.Controllers;

/// <summary>Inbound API for other systems (HRIS, timekeeping, billing). Authenticated by API key only.</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/ingest")]
[Authorize(AuthenticationSchemes = ApiKeyDefaults.Scheme)]
[Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("ingest")]
public class IngestController(
    IIngestionService ingest, ClientPortal.Core.Services.Operations.IManpowerService manpower, ClientPortal.Core.Services.Operations.IBrandingService branding) : ControllerBase
{
    /// <summary>The agency's name and logo, as its HRIS company has them (the last row sent is the current one).</summary>
    [HttpPut("branding")]
    public async Task<IngestResult> Branding(IReadOnlyList<BrandingIngest> rows, CancellationToken ct) => await branding.UpsertAsync(User.ToIngestContext(), rows, ct);

    /// <summary>Approved manpower requests the scheduling system has not picked up yet.</summary>
    [HttpGet("manpower")]
    public async Task<IReadOnlyList<ClientPortal.Core.Models.DispatchRequestDto>> PendingManpower(CancellationToken ct) => await manpower.PendingDispatchAsync(User.ToIngestContext(), ct);

    [HttpPost("manpower/{id:guid}/dispatched")]
    public async Task<IActionResult> Dispatched(Guid id, CancellationToken ct)
    {
        await manpower.MarkDispatchedAsync(User.ToIngestContext(), id, ct);
        return Ok();
    }

    [HttpPut("clients")]
    public async Task<IngestResult> Clients(IReadOnlyList<ClientIngest> rows, CancellationToken ct) => await ingest.UpsertClientsAsync(User.ToIngestContext(), rows, ct);

    [HttpPut("sites")]
    public async Task<IngestResult> Sites(IReadOnlyList<SiteIngest> rows, CancellationToken ct) => await ingest.UpsertSitesAsync(User.ToIngestContext(), rows, ct);

    [HttpPut("posts")]
    public async Task<IngestResult> Posts(IReadOnlyList<PostIngest> rows, CancellationToken ct) => await ingest.UpsertPostsAsync(User.ToIngestContext(), rows, ct);

    [HttpPut("guards")]
    public async Task<IngestResult> Guards(IReadOnlyList<GuardIngest> rows, CancellationToken ct) => await ingest.UpsertGuardsAsync(User.ToIngestContext(), rows, ct);

    [HttpPut("schedules")]
    public async Task<IngestResult> Schedules(IReadOnlyList<ScheduleIngest> rows, CancellationToken ct) => await ingest.UpsertSchedulesAsync(User.ToIngestContext(), rows, ct);

    [HttpPut("invoices")]
    public async Task<IngestResult> Invoices(IReadOnlyList<IngestInvoice> rows, CancellationToken ct) => await ingest.UpsertInvoicesAsync(User.ToIngestContext(), rows, ct);

    [HttpPut("dtr")]
    public async Task<IngestResult> Dtr(IReadOnlyList<DtrIngest> rows, CancellationToken ct) => await ingest.UpsertDtrAsync(User.ToIngestContext(), rows, ct);
}

/// <summary>Agency staff manage the API keys integrations use.</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/integration-sources")]
[Authorize(AuthenticationSchemes = "Portal")]
public class IntegrationSourcesController(IIntegrationSourceService sources, IActorAccessor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<SourceDto>> List(CancellationToken ct) => await sources.ListAsync(actor.Current, ct);

    [HttpPost]
    public async Task<SourceKeyDto> Create(CreateSourceRequest request, CancellationToken ct) => await sources.CreateAsync(actor.Current, request, ct);

    [HttpPost("{id:guid}/rotate")]
    public async Task<SourceKeyDto> Rotate(Guid id, CancellationToken ct) => await sources.RotateAsync(actor.Current, id, ct);

    [HttpPut("{id:guid}/active")]
    public async Task<SourceDto> Active(Guid id, SetActiveRequest request, CancellationToken ct) => await sources.SetActiveAsync(actor.Current, id, request.Active, ct);
}

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/dtr")]
[Authorize(AuthenticationSchemes = "Portal")]
public class DtrController(IDtrQueryService dtr, IDtrPeriodService periods, IActorAccessor actor) : ControllerBase
{
    [HttpGet]
    public async Task<DtrPage> List([FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] Guid? clientId, [FromQuery] Guid? siteId, [FromQuery] Guid? postId,
        [FromQuery] string? shift, [FromQuery] string? guard, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        await dtr.ListAsync(actor.Current, new DtrQuery(clientId, from, to, siteId, postId, shift, guard, page, pageSize), ct);

    [HttpGet("headcount")]
    public async Task<IReadOnlyList<HeadcountRow>> Headcount([FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] Guid? clientId, [FromQuery] Guid? siteId,
        [FromQuery] Guid? postId, CancellationToken ct = default) =>
        await dtr.HeadcountAsync(actor.Current, new DtrQuery(clientId, from, to, siteId, postId, null, null), ct);

    [HttpGet("export.csv")]
    public async Task<IActionResult> Export([FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] Guid? clientId, [FromQuery] Guid? siteId, [FromQuery] Guid? postId,
        [FromQuery] string? shift, [FromQuery] string? guard, CancellationToken ct = default)
    {
        var csv = await dtr.ExportCsvAsync(actor.Current, new DtrQuery(clientId, from, to, siteId, postId, shift, guard), ct);
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv", $"time-logs-{from:yyyyMMdd}-{to:yyyyMMdd}.csv");
    }

    [HttpGet("{id:guid}/punches")]
    public async Task<IReadOnlyList<PunchDto>> Punches(Guid id, CancellationToken ct) => await dtr.PunchesAsync(actor.Current, id, ct);

    [HttpPost("{id:guid}/flags")]
    public async Task<FlagDto> Flag(Guid id, FlagRequest request, CancellationToken ct) => await periods.AddFlagAsync(actor.Current, id, request, ct);

    [HttpGet("flags")]
    public async Task<IReadOnlyList<ClientFlagDto>> Flags([FromQuery] Guid? clientId, [FromQuery] bool includeResolved = false, CancellationToken ct = default) =>
        await periods.ListFlagsAsync(actor.Current, clientId, includeResolved, ct);

    [HttpPut("flags/{flagId:guid}/resolve")]
    public async Task<IActionResult> Resolve(Guid flagId, CancellationToken ct)
    {
        await periods.ResolveFlagAsync(actor.Current, flagId, ct);
        return Ok();
    }
}

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/dtr-periods")]
[Authorize(AuthenticationSchemes = "Portal")]
public class DtrPeriodsController(IDtrPeriodService periods, IActorAccessor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<PeriodDto>> List([FromQuery] Guid? clientId, CancellationToken ct) => await periods.ListAsync(actor.Current, clientId, ct);

    /// <summary>Which lines still block verification (missing or duplicate punches).</summary>
    [HttpPost("preview")]
    public async Task<IReadOnlyList<BlockingRecord>> Preview(VerifyPeriodRequest request, CancellationToken ct) => await periods.PreviewAsync(actor.Current, request, ct);

    [HttpPost("verify")]
    public async Task<PeriodDto> Verify(VerifyPeriodRequest request, CancellationToken ct) => await periods.VerifyAsync(actor.Current, request, ct);

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Reopen(Guid id, CancellationToken ct)
    {
        await periods.ReopenAsync(actor.Current, id, ct);
        return Ok();
    }

    [HttpPost("{id:guid}/sign-off")]
    public async Task<PeriodDto> SignOff(Guid id, CancellationToken ct) => await periods.SignOffAsync(actor.Current, id, ct);
}

