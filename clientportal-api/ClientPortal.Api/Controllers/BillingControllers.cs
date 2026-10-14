using System.Text;
using Asp.Versioning;
using ClientPortal.Api.Security;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Services.Billing;
using ClientPortal.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClientPortal.Api.Controllers;

public static class FormFileExtensions
{
    /// <summary>Reads an uploaded file into memory, refusing anything over the cap before it is fully read.</summary>
    public static async Task<UploadedFile> ToUploadAsync(this IFormFile? file, long maxBytes, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            throw new PortalException("Attach a file.");
        if (file.Length > maxBytes)
            throw new PortalException($"The file is larger than {maxBytes / (1024 * 1024)} MB.", 413);
        await using var stream = file.OpenReadStream();
        using var buffer = new MemoryStream((int)file.Length);
        await stream.CopyToAsync(buffer, ct);
        return new UploadedFile(file.FileName, file.ContentType, buffer.ToArray());
    }
}

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/billing")]
[Authorize(AuthenticationSchemes = "Portal")]
public class BillingProfileController(IBillingProfileService billing, IActorAccessor actor) : ControllerBase
{
    [HttpGet("profile")]
    public async Task<BillingProfileDto> Profile([FromQuery] Guid? clientId, CancellationToken ct) => await billing.GetAsync(actor.Billing, clientId, ct);

    [HttpPut("profile")]
    public async Task<BillingProfileDto> SaveProfile([FromQuery] Guid? clientId, BillingProfileDto request, CancellationToken ct) =>
        await billing.SaveAsync(actor.Billing, clientId, request, ct);

    [HttpGet("rates")]
    public async Task<IReadOnlyList<RateDto>> Rates([FromQuery] Guid? clientId, CancellationToken ct) => await billing.ListRatesAsync(actor.Billing, clientId, ct);

    [HttpPost("rates")]
    public async Task<RateDto> AddRate([FromQuery] Guid? clientId, RateRequest request, CancellationToken ct) => await billing.AddRateAsync(actor.Billing, clientId, request, ct);
}

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/invoices")]
[Authorize(AuthenticationSchemes = "Portal")]
public class InvoicesController(IInvoiceService invoices, IActorAccessor actor, Microsoft.Extensions.Options.IOptions<PortalSettings> settings) : ControllerBase
{
    private const long RequestCap = 12 * 1024 * 1024;

    [HttpGet]
    public async Task<InvoicePage> List([FromQuery] Guid? clientId, [FromQuery] InvoiceStatus? status, [FromQuery] string? search, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        await invoices.ListAsync(actor.Billing, new InvoiceQuery(clientId, status, search, page, pageSize), ct);

    [HttpGet("{id:guid}")]
    public async Task<InvoiceDetailDto> Get(Guid id, CancellationToken ct) => await invoices.GetAsync(actor.Billing, id, ct);

    [HttpPost("generate")]
    public async Task<InvoiceDetailDto> Generate(GenerateInvoiceRequest request, CancellationToken ct) => await invoices.GenerateAsync(actor.Billing, request, ct);

    [HttpPost("upload")]
    [RequestSizeLimit(RequestCap)]
    public async Task<InvoiceDetailDto> Upload([FromForm] UploadInvoiceForm form, CancellationToken ct) =>
        await invoices.UploadAsync(actor.Billing, form.ToRequest(), await form.File.ToUploadAsync(settings.Value.MaxUploadBytes, ct), ct);

    [HttpPut("{id:guid}/file")]
    [RequestSizeLimit(RequestCap)]
    public async Task<InvoiceDetailDto> ReplaceFile(Guid id, IFormFile? file, CancellationToken ct) =>
        await invoices.ReplaceFileAsync(actor.Billing, id, await file.ToUploadAsync(settings.Value.MaxUploadBytes, ct), ct);

    [HttpPost("{id:guid}/adjustments")]
    public async Task<InvoiceDetailDto> AddAdjustment(Guid id, AdjustmentRequest request, CancellationToken ct) => await invoices.AddAdjustmentAsync(actor.Billing, id, request, ct);

    [HttpDelete("{id:guid}/adjustments/{lineId:guid}")]
    public async Task<InvoiceDetailDto> RemoveAdjustment(Guid id, Guid lineId, CancellationToken ct) => await invoices.RemoveAdjustmentAsync(actor.Billing, id, lineId, ct);

    [HttpPut("{id:guid}/delivery")]
    public async Task<InvoiceDetailDto> Delivery(Guid id, DeliveryRequest request, CancellationToken ct) => await invoices.SetDeliveryAsync(actor.Billing, id, request, ct);

    [HttpPost("{id:guid}/submit")]
    public async Task<InvoiceDetailDto> Submit(Guid id, CancellationToken ct) => await invoices.SubmitAsync(actor.Billing, id, ct);

    [HttpPost("{id:guid}/approve")]
    public async Task<InvoiceDetailDto> Approve(Guid id, CancellationToken ct) => await invoices.ApproveAsync(actor.Billing, id, ct);

    [HttpPost("{id:guid}/issue")]
    public async Task<InvoiceDetailDto> Issue(Guid id, CancellationToken ct) => await invoices.IssueAsync(actor.Billing, id, ct);

    [HttpPost("{id:guid}/resend")]
    public async Task<InvoiceDetailDto> Resend(Guid id, SendInvoiceRequest request, CancellationToken ct) => await invoices.ResendAsync(actor.Billing, id, request, ct);

    [HttpPost("{id:guid}/void")]
    public async Task<InvoiceDetailDto> Void(Guid id, ReasonRequest request, CancellationToken ct) => await invoices.VoidAsync(actor.Billing, id, request.Reason, ct);

    // Downloads: agency staff and the client's own users, each under their own rules (see InvoiceService).
    [HttpGet("{id:guid}/file")]
    public async Task<IActionResult> File(Guid id, CancellationToken ct)
    {
        var (content, name, type) = await invoices.OpenFileAsync(actor.Billing, id, ct);
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(content, type, name);
    }

    [HttpGet("{id:guid}/dtr-summary.csv")]
    public async Task<IActionResult> DtrSummary(Guid id, CancellationToken ct) =>
        File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(await invoices.DtrSummaryCsvAsync(actor.Billing, id, ct))).ToArray(), "text/csv", $"dtr-summary-{id:N}.csv");

    [HttpGet("{id:guid}/print")]
    public async Task<IActionResult> Print(Guid id, CancellationToken ct) => Content(await invoices.PrintableAsync(actor.Billing, id, ct), "text/html", Encoding.UTF8);
}

public class UploadInvoiceForm
{
    public Guid? ClientId { get; set; }
    public string Number { get; set; } = string.Empty;
    public DateOnly InvoiceDate { get; set; }
    public DateOnly DueDate { get; set; }
    public DateOnly PeriodFrom { get; set; }
    public DateOnly PeriodTo { get; set; }
    public decimal Subtotal { get; set; }
    public decimal VatAmount { get; set; }
    public string? Notes { get; set; }
    public IFormFile? File { get; set; }

    public UploadInvoiceRequest ToRequest() => new(ClientId, Number, InvoiceDate, DueDate, PeriodFrom, PeriodTo, Subtotal, VatAmount, Notes);
}

public class ProofForm
{
    public DateOnly PaymentDate { get; set; }
    public decimal Amount { get; set; }
    public PaymentMethod Method { get; set; }
    public string Reference { get; set; } = string.Empty;
    public Guid? InvoiceId { get; set; }
    public string? Notes { get; set; }
    public IFormFile? File { get; set; }

    public SubmitProofRequest ToRequest() => new(PaymentDate, Amount, Method, Reference, InvoiceId, Notes);
}

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/payments")]
[Authorize(AuthenticationSchemes = "Portal")]
public class PaymentsController(IPaymentService payments, IActorAccessor actor, Microsoft.Extensions.Options.IOptions<PortalSettings> settings) : ControllerBase
{
    private const long RequestCap = 12 * 1024 * 1024;

    [HttpGet]
    public async Task<IReadOnlyList<PaymentDto>> List([FromQuery] Guid? clientId, [FromQuery] PaymentRecordStatus? status, CancellationToken ct) =>
        await payments.ListAsync(actor.Billing, clientId, status, ct);

    [HttpPost]
    public async Task<PaymentDto> Record(RecordPaymentRequest request, CancellationToken ct) => await payments.RecordAsync(actor.Billing, request, ct);

    [HttpPost("{id:guid}/confirm")]
    public async Task<PaymentDto> Confirm(Guid id, ConfirmPaymentRequest request, CancellationToken ct) => await payments.ConfirmAsync(actor.Billing, id, request, ct);

    [HttpPost("{id:guid}/reject")]
    public async Task<PaymentDto> Reject(Guid id, ReasonRequest request, CancellationToken ct) => await payments.RejectAsync(actor.Billing, id, request.Reason, ct);

    [HttpPost("{id:guid}/allocate")]
    public async Task<PaymentDto> Allocate(Guid id, AllocatePaymentRequest request, CancellationToken ct) => await payments.AllocateAsync(actor.Billing, id, request, ct);

    [HttpPut("{id:guid}/check-status")]
    public async Task<PaymentDto> CheckStatus(Guid id, CheckStatusRequest request, CancellationToken ct) => await payments.SetCheckStatusAsync(actor.Billing, id, request.Status, ct);

    [HttpGet("{id:guid}/proof")]
    public async Task<IActionResult> Proof(Guid id, CancellationToken ct)
    {
        var (content, name, type) = await payments.OpenProofAsync(actor.Billing, id, ct);
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(content, type, name);
    }

    // Client-facing
    [HttpGet("mine")]
    public async Task<IReadOnlyList<PaymentSummaryDto>> Mine(CancellationToken ct) => await payments.PortalListAsync(actor.Billing, ct);

    [HttpPost("proof")]
    [RequestSizeLimit(RequestCap)]
    public async Task<PaymentSummaryDto> SubmitProof([FromForm] ProofForm form, CancellationToken ct) =>
        await payments.SubmitProofAsync(actor.Billing, form.ToRequest(), await form.File.ToUploadAsync(settings.Value.MaxUploadBytes, ct), ct);
}

/// <summary>What a client sees of its own billing: invoices made visible to it, its balance and its payments.</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/portal")]
[Authorize(AuthenticationSchemes = "Portal")]
public class PortalBillingController(IInvoiceService invoices, IActorAccessor actor) : ControllerBase
{
    [HttpGet("invoices")]
    public async Task<InvoicePage> List([FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        await invoices.PortalListAsync(actor.Billing, page, pageSize, ct);

    [HttpGet("invoices/{id:guid}")]
    public async Task<InvoiceDetailDto> Get(Guid id, CancellationToken ct) => await invoices.PortalGetAsync(actor.Billing, id, ct);

    [HttpGet("balance")]
    public async Task<ClientBalanceDto> Balance(CancellationToken ct) => await invoices.PortalBalanceAsync(actor.Billing, ct);
}
