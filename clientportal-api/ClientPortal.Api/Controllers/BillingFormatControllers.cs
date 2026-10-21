using Asp.Versioning;
using ClientPortal.Api.Security;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Services.Billing;
using ClientPortal.Core.Services.Billing.Documents;
using ClientPortal.Core.Services.Billing.Formats;
using ClientPortal.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace ClientPortal.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/billing-formats")]
[Authorize(AuthenticationSchemes = "Portal")]
public class BillingFormatsController(IBillingFormatService formats, IActorAccessor actor) : ControllerBase
{
    /// <summary>The section types (with their columns and options), for the format editor.</summary>
    [HttpGet("catalog")]
    public FormatCatalogDto Catalog() => formats.Catalog();

    [HttpGet]
    public async Task<IReadOnlyList<BillingFormatSummaryDto>> List(CancellationToken ct) => await formats.ListAsync(actor.Billing, ct);

    [HttpGet("{id:guid}")]
    public async Task<BillingFormatDto> Get(Guid id, CancellationToken ct) => await formats.GetAsync(actor.Billing, id, ct);

    [HttpPost]
    public async Task<BillingFormatDto> Create(BillingFormatRequest request, CancellationToken ct) => await formats.CreateAsync(actor.Billing, request, ct);

    [HttpPut("{id:guid}")]
    public async Task<BillingFormatDto> Update(Guid id, BillingFormatRequest request, CancellationToken ct) => await formats.UpdateAsync(actor.Billing, id, request, ct);

    [HttpPost("{id:guid}/clone")]
    public async Task<BillingFormatDto> Clone(Guid id, CloneFormatRequest request, CancellationToken ct) => await formats.CloneAsync(actor.Billing, id, request, ct);

    [HttpPut("{id:guid}/active")]
    public async Task<BillingFormatDto> SetActive(Guid id, ActiveFlagRequest request, CancellationToken ct) => await formats.SetActiveAsync(actor.Billing, id, request.Active, ct);
}

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/number-series")]
[Authorize(AuthenticationSchemes = "Portal")]
public class NumberSeriesController(INumberSeriesService series, IActorAccessor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<NumberSeriesDto>> List(CancellationToken ct) => await series.ListAsync(actor.Billing, ct);

    [HttpPost]
    public async Task<NumberSeriesDto> Create(NumberSeriesRequest request, CancellationToken ct) => await series.CreateAsync(actor.Billing, request, ct);

    [HttpPut("{id:guid}")]
    public async Task<NumberSeriesDto> Update(Guid id, NumberSeriesRequest request, CancellationToken ct) => await series.UpdateAsync(actor.Billing, id, request, ct);
}

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/billing/arrangements")]
[Authorize(AuthenticationSchemes = "Portal")]
public class ArrangementsController(IArrangementService arrangements, IActorAccessor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<ArrangementDto>> List([FromQuery] Guid clientId, CancellationToken ct) => await arrangements.ListAsync(actor.Billing, clientId, ct);

    [HttpGet("{id:guid}")]
    public async Task<ArrangementDto> Get(Guid id, CancellationToken ct) => await arrangements.GetAsync(actor.Billing, id, ct);

    [HttpGet("posts")]
    public async Task<IReadOnlyList<PostOptionDto>> Posts([FromQuery] Guid clientId, CancellationToken ct) => await arrangements.ListPostsAsync(actor.Billing, clientId, ct);

    [HttpPost]
    public async Task<ArrangementDto> Create([FromQuery] Guid clientId, ArrangementRequest request, CancellationToken ct) =>
        await arrangements.CreateAsync(actor.Billing, clientId, request, ct);

    [HttpPut("{id:guid}")]
    public async Task<ArrangementDto> Update(Guid id, ArrangementRequest request, CancellationToken ct) => await arrangements.UpdateAsync(actor.Billing, id, request, ct);

    [HttpPost("groups/{groupId:guid}/rates")]
    public async Task<ArrangementDto> AddRate(Guid groupId, ArrangementRateRequest request, CancellationToken ct) =>
        await arrangements.AddRateAsync(actor.Billing, groupId, request, ct);
}

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/billing-runs")]
[Authorize(AuthenticationSchemes = "Portal")]
public class BillingRunsController(IBillingRunService runs, IActorAccessor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<BillingRunDto>> List([FromQuery] Guid clientId, CancellationToken ct) => await runs.ListAsync(actor.Billing, clientId, ct);

    [HttpGet("{id:guid}")]
    public async Task<BillingRunDto> Get(Guid id, CancellationToken ct) => await runs.GetAsync(actor.Billing, id, ct);

    [HttpPost("preview")]
    public async Task<BillingRunPreviewDto> Preview(BillingRunRequest request, CancellationToken ct) => await runs.PreviewAsync(actor.Billing, request, ct);

    [HttpPost]
    public async Task<BillingRunDto> Generate(BillingRunRequest request, CancellationToken ct) => await runs.GenerateAsync(actor.Billing, request, ct);
}

/// <summary>Corrections carried into a client's next billing cycle.</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/billing/adjustments")]
[Authorize(AuthenticationSchemes = "Portal")]
public class BillingAdjustmentsController(IBillingAdjustmentService adjustments, IActorAccessor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<BillingAdjustmentDto>> List([FromQuery] Guid clientId, [FromQuery] AdjustmentStatus? status, CancellationToken ct) =>
        await adjustments.ListAsync(actor.Billing, clientId, status, ct);

    [HttpPost]
    public async Task<BillingAdjustmentDto> Create(CreateBillingAdjustmentRequest request, CancellationToken ct) =>
        await adjustments.CreateAsync(actor.Billing, request, ct);

    [HttpPost("{id:guid}/cancel")]
    public async Task<BillingAdjustmentDto> Cancel(Guid id, CancellationToken ct) => await adjustments.CancelAsync(actor.Billing, id, ct);
}

public class AttachmentForm
{
    public AttachmentCategory Category { get; set; }
    public string Title { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IncludeInPacket { get; set; } = true;
    public bool VisibleToClient { get; set; } = true;
    public IFormFile? File { get; set; }

    public AttachmentRequest ToRequest() => new(Category, Title, SortOrder, IncludeInPacket, VisibleToClient);
}

/// <summary>Invoice attachments and format-priced computations. Agency staff and the client's own users, each under their own rules.</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/invoices")]
[Authorize(AuthenticationSchemes = "Portal")]
public class InvoiceDocumentsController(
    IInvoiceService invoices, IInvoiceAttachmentService attachments, IBillingDocumentService documents, IActorAccessor actor, IOptions<PortalSettings> settings)
    : ControllerBase
{
    private const long RequestCap = 12 * 1024 * 1024;

    /// <summary>The billing packet as data: header and sections of blocks (the web apps build the Excel workbook from it).</summary>
    [HttpGet("{id:guid}/document")]
    public async Task<BillingDocument> Document(Guid id, CancellationToken ct) => await documents.DocumentAsync(actor.Billing, id, ct);

    /// <summary>The billing packet as one PDF: the generated sections, then the uploaded attachments. Shown inline so it opens in a new tab.</summary>
    [HttpGet("{id:guid}/packet.pdf")]
    public async Task<IActionResult> Packet(Guid id, CancellationToken ct)
    {
        var (content, name) = await documents.PacketPdfAsync(actor.Billing, id, ct);
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentDisposition = $"inline; filename=\"{name}\"";
        return File(content, "application/pdf");
    }

    [HttpPut("{id:guid}/number")]
    public async Task<InvoiceDetailDto> SetNumber(Guid id, SetNumberRequest request, CancellationToken ct) => await invoices.SetNumberAsync(actor.Billing, id, request.Number, ct);

    [HttpGet("{id:guid}/time-logs")]
    public async Task<IReadOnlyList<InvoiceTimeLogDto>> TimeLogs(Guid id, CancellationToken ct) => await invoices.TimeLogsAsync(actor.Billing, id, ct);

    [HttpGet("{id:guid}/computation")]
    public async Task<InvoiceComputationDto> Computation(Guid id, CancellationToken ct) => await invoices.ComputationAsync(actor.Billing, id, ct);

    [HttpGet("{id:guid}/attachments")]
    public async Task<IReadOnlyList<InvoiceAttachmentDto>> Attachments(Guid id, CancellationToken ct) => await attachments.ListAsync(actor.Billing, id, ct);

    [HttpPost("{id:guid}/attachments")]
    [RequestSizeLimit(RequestCap)]
    public async Task<InvoiceAttachmentDto> Upload(Guid id, [FromForm] AttachmentForm form, CancellationToken ct) =>
        await attachments.UploadAsync(actor.Billing, id, form.ToRequest(), await form.File.ToUploadAsync(settings.Value.MaxUploadBytes, ct), ct);

    [HttpPut("attachments/{attachmentId:guid}")]
    public async Task<InvoiceAttachmentDto> UpdateAttachment(Guid attachmentId, AttachmentRequest request, CancellationToken ct) =>
        await attachments.UpdateAsync(actor.Billing, attachmentId, request, ct);

    [HttpDelete("attachments/{attachmentId:guid}")]
    public async Task<IActionResult> RemoveAttachment(Guid attachmentId, CancellationToken ct)
    {
        await attachments.RemoveAsync(actor.Billing, attachmentId, ct);
        return NoContent();
    }

    [HttpGet("attachments/{attachmentId:guid}/file")]
    public async Task<IActionResult> AttachmentFile(Guid attachmentId, CancellationToken ct)
    {
        var (content, name, type) = await attachments.OpenAsync(actor.Billing, attachmentId, ct);
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(content, type, name);
    }
}
