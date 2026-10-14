using System.Text;
using Asp.Versioning;
using ClientPortal.Api.Security;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Services.Billing;
using ClientPortal.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace ClientPortal.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/collections")]
[Authorize(AuthenticationSchemes = "Portal")]
public class CollectionsController(ICollectionsService collections, IWithholding2307Service history, IActorAccessor actor) : ControllerBase
{
    [HttpGet("overdue")]
    public async Task<IReadOnlyList<OverdueRow>> Overdue([FromQuery] Guid? clientId, CancellationToken ct) => await collections.OverdueAsync(actor.Billing, clientId, ct);

    [HttpGet("invoices/{invoiceId:guid}/notes")]
    public async Task<IReadOnlyList<CollectionNoteDto>> Notes(Guid invoiceId, CancellationToken ct) => await collections.NotesAsync(actor.Billing, invoiceId, ct);

    [HttpPost("invoices/{invoiceId:guid}/notes")]
    public async Task<CollectionNoteDto> AddNote(Guid invoiceId, CollectionNoteRequest request, CancellationToken ct) => await collections.AddNoteAsync(actor.Billing, invoiceId, request, ct);

    /// <summary>Who changed the invoice, when and what, including its payments' memos, disputes and certificates.</summary>
    [HttpGet("invoices/{invoiceId:guid}/history")]
    public async Task<IReadOnlyList<HistoryEntry>> History(Guid invoiceId, CancellationToken ct) => await history.InvoiceHistoryAsync(actor.Billing, invoiceId, ct);
}

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/reports")]
[Authorize(AuthenticationSchemes = "Portal")]
public class ReportsController(ICollectionsService collections, IActorAccessor actor) : ControllerBase
{
    [HttpGet("dashboard")]
    public async Task<DashboardDto> Dashboard([FromQuery] Guid? clientId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) =>
        await collections.DashboardAsync(actor.Billing, clientId, from, to, ct);

    [HttpGet("aging")]
    public async Task<AgingReport> Aging([FromQuery] Guid? clientId, [FromQuery] DateOnly? asOf, CancellationToken ct) => await collections.AgingAsync(actor.Billing, clientId, asOf, ct);

    [HttpGet("collections")]
    public async Task<CollectionsReport> Collections([FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] Guid? clientId, [FromQuery] PaymentMethod? method, CancellationToken ct) =>
        await collections.CollectionsReportAsync(actor.Billing, clientId, from, to, method, ct);

    [HttpGet("billing-summary")]
    public async Task<IReadOnlyList<BillingSummaryRow>> BillingSummary([FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct) =>
        await collections.BillingSummaryAsync(actor.Billing, from, to, ct);

    [HttpGet("missing-2307")]
    public async Task<IReadOnlyList<Missing2307Row>> Missing2307([FromQuery] Guid? clientId, CancellationToken ct) => await collections.Missing2307Async(actor.Billing, clientId, ct);
}

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/disputes")]
[Authorize(AuthenticationSchemes = "Portal")]
public class DisputesController(IDisputeService disputes, IActorAccessor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<DisputeSummaryDto>> List([FromQuery] Guid? clientId, [FromQuery] DisputeStatus? status, CancellationToken ct) =>
        await disputes.ListAsync(actor.Billing, clientId, status, ct);

    [HttpGet("{id:guid}")]
    public async Task<DisputeDetailDto> Get(Guid id, CancellationToken ct) => await disputes.GetAsync(actor.Billing, id, ct);

    [HttpPost]
    public async Task<DisputeDetailDto> Create(CreateDisputeRequest request, CancellationToken ct) => await disputes.CreateAsync(actor.Billing, request, ct);

    [HttpPost("{id:guid}/comments")]
    public async Task<DisputeDetailDto> Comment(Guid id, CommentRequest request, CancellationToken ct) => await disputes.CommentAsync(actor.Billing, id, request.Body, ct);

    [HttpPost("{id:guid}/review")]
    public async Task<DisputeDetailDto> Review(Guid id, CancellationToken ct) => await disputes.StartReviewAsync(actor.Billing, id, ct);

    [HttpPost("{id:guid}/resolve")]
    public async Task<DisputeDetailDto> Resolve(Guid id, ResolveDisputeRequest request, CancellationToken ct) => await disputes.ResolveAsync(actor.Billing, id, request, ct);
}

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/memos")]
[Authorize(AuthenticationSchemes = "Portal")]
public class MemosController(IMemoService memos, IActorAccessor actor) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<MemoDto>> List([FromQuery] Guid? clientId, [FromQuery] Guid? invoiceId, CancellationToken ct) => await memos.ListAsync(actor.Billing, clientId, invoiceId, ct);

    [HttpPost]
    public async Task<MemoDto> Create(CreateMemoRequest request, CancellationToken ct) => await memos.CreateAsync(actor.Billing, request, ct);
}

public class Upload2307Form
{
    public Guid InvoiceId { get; set; }
    public decimal AmountWithheld { get; set; }
    public DateOnly ReceivedDate { get; set; }
    public string? Reference { get; set; }
    public IFormFile? File { get; set; }
}

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/withholding")]
[Authorize(AuthenticationSchemes = "Portal")]
public class WithholdingController(IWithholding2307Service certificates, IActorAccessor actor, IOptions<PortalSettings> settings) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<Cert2307Dto>> List([FromQuery] Guid? clientId, [FromQuery] Guid? invoiceId, CancellationToken ct) => await certificates.ListAsync(actor.Billing, clientId, invoiceId, ct);

    [HttpPost]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<Cert2307Dto> Upload([FromForm] Upload2307Form form, CancellationToken ct) =>
        await certificates.UploadAsync(actor.Billing, new Upload2307Request(form.InvoiceId, form.AmountWithheld, form.ReceivedDate, form.Reference),
            await form.File.ToUploadAsync(settings.Value.MaxUploadBytes, ct), ct);

    [HttpGet("{id:guid}/file")]
    public async Task<IActionResult> File(Guid id, CancellationToken ct)
    {
        var (content, name, type) = await certificates.OpenFileAsync(actor.Billing, id, ct);
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(content, type, name);
    }
}

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/statements")]
[Authorize(AuthenticationSchemes = "Portal")]
public class StatementsController(IStatementService statements, IActorAccessor actor) : ControllerBase
{
    [HttpGet]
    public async Task<StatementDto> Get([FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] Guid? clientId, CancellationToken ct) =>
        await statements.BuildAsync(actor.Billing, clientId, from, to, ct);

    [HttpGet("print")]
    public async Task<IActionResult> Print([FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] Guid? clientId, CancellationToken ct) =>
        Content(await statements.RenderHtmlAsync(actor.Billing, clientId, from, to, ct), "text/html", Encoding.UTF8);

    [HttpPost("email")]
    public async Task<object> Email([FromQuery] Guid clientId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct) =>
        new { sentTo = await statements.EmailAsync(actor.Billing, clientId, from, to, ct) };
}
