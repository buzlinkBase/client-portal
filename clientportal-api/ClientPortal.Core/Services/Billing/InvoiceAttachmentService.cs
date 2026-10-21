using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClientPortal.Core.Services.Billing;

public interface IInvoiceAttachmentService
{
    Task<IReadOnlyList<InvoiceAttachmentDto>> ListAsync(Actor actor, Guid invoiceId, CancellationToken ct = default);
    Task<InvoiceAttachmentDto> UploadAsync(Actor actor, Guid invoiceId, AttachmentRequest request, UploadedFile file, CancellationToken ct = default);
    Task<InvoiceAttachmentDto> UpdateAsync(Actor actor, Guid id, AttachmentRequest request, CancellationToken ct = default);
    Task RemoveAsync(Actor actor, Guid id, CancellationToken ct = default);
    Task<(Stream Content, string FileName, string ContentType)> OpenAsync(Actor actor, Guid id, CancellationToken ct = default);
}

/// <summary>
/// Supporting files of an invoice: signed DTRs, overtime requests, missed-log forms, the official sales invoice. They can be added until
/// the invoice is voided (a signed copy often comes back after issue) but only removed before it is issued. Client users see the ones
/// marked visible, on invoices they can see.
/// </summary>
public sealed class InvoiceAttachmentService(IPortalDb db, IFileStore files, IActivityRecorder activity, IOptions<PortalSettings> options, TimeProvider clock)
    : IInvoiceAttachmentService
{
    public const int MaxPerInvoice = 30;

    public async Task<IReadOnlyList<InvoiceAttachmentDto>> ListAsync(Actor actor, Guid invoiceId, CancellationToken ct = default)
    {
        var invoice = await ReadableInvoiceAsync(actor, invoiceId, ct);
        var q = db.InvoiceAttachments.Where(a => a.InvoiceId == invoice.Id);
        if (!actor.IsAgency)
            q = q.Where(a => a.VisibleToClient);
        return (await q.OrderBy(a => a.SortOrder).ThenBy(a => a.UploadedAt).ToListAsync(ct)).Select(Map).ToList();
    }

    public async Task<InvoiceAttachmentDto> UploadAsync(Actor actor, Guid invoiceId, AttachmentRequest request, UploadedFile file, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var invoice = await AgencyInvoiceAsync(actor, invoiceId, ct);
        if (invoice.Status == InvoiceStatus.Voided)
            throw new PortalException("The invoice is void.", 409);
        if (await db.InvoiceAttachments.CountAsync(a => a.InvoiceId == invoice.Id, ct) >= MaxPerInvoice)
            throw new PortalException($"An invoice can have at most {MaxPerInvoice} attachments.", 409);

        var title = Title(request.Title, file.FileName);
        var checkedFile = FileGuard.Validate(file.Content, options.Value.MaxUploadBytes);
        var key = FileGuard.NewKey(invoice.AgencyId, invoice.ClientId, "invoice-attachments", checkedFile.Extension);
        await files.SaveAsync(key, new MemoryStream(file.Content), checkedFile.ContentType, ct);

        var now = clock.GetUtcNow().UtcDateTime;
        var attachment = new InvoiceAttachment
        {
            AgencyId = invoice.AgencyId, InvoiceId = invoice.Id, Category = request.Category, Title = title, FileKey = key,
            FileName = FileGuard.DisplayName(file.FileName, "attachment" + checkedFile.Extension), ContentType = checkedFile.ContentType, SizeBytes = file.Content.LongLength,
            SortOrder = request.SortOrder, IncludeInPacket = request.IncludeInPacket, VisibleToClient = request.VisibleToClient, UploadedBy = actor.Name,
            UploadedAt = now, CreatedAt = now, UpdatedAt = now,
        };
        db.InvoiceAttachments.Add(attachment);
        activity.Record(invoice.AgencyId, invoice.ClientId, actor.UserId, "invoice.attachment-added", "invoice", $"{invoice.Number}: {title}", entityId: invoice.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return Map(attachment);
    }

    public async Task<InvoiceAttachmentDto> UpdateAsync(Actor actor, Guid id, AttachmentRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var attachment = await AttachmentAsync(actor, id, ct);
        var invoice = await AgencyInvoiceAsync(actor, attachment.InvoiceId, ct);
        if (invoice.Status == InvoiceStatus.Voided)
            throw new PortalException("The invoice is void.", 409);

        attachment.Category = request.Category;
        attachment.Title = Title(request.Title, attachment.FileName);
        attachment.SortOrder = request.SortOrder;
        attachment.IncludeInPacket = request.IncludeInPacket;
        attachment.VisibleToClient = request.VisibleToClient;
        attachment.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        activity.Record(invoice.AgencyId, invoice.ClientId, actor.UserId, "invoice.attachment-updated", "invoice", $"{invoice.Number}: {attachment.Title}", entityId: invoice.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return Map(attachment);
    }

    public async Task RemoveAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var attachment = await AttachmentAsync(actor, id, ct);
        var invoice = await AgencyInvoiceAsync(actor, attachment.InvoiceId, ct);
        if (invoice.Status is InvoiceStatus.Issued or InvoiceStatus.Voided)
            throw new PortalException("The invoice was already issued, so its attachments stay on record. Hide it from the client instead.", 409);

        db.InvoiceAttachments.Remove(attachment);
        activity.Record(invoice.AgencyId, invoice.ClientId, actor.UserId, "invoice.attachment-removed", "invoice", $"{invoice.Number}: {attachment.Title}", entityId: invoice.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
    }

    public async Task<(Stream Content, string FileName, string ContentType)> OpenAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        var attachment = await db.InvoiceAttachments.FirstOrDefaultAsync(a => a.Id == id && a.AgencyId == actor.AgencyId, ct) ?? throw new PortalException("Attachment not found.", 404);
        await ReadableInvoiceAsync(actor, attachment.InvoiceId, ct);
        if (!actor.IsAgency && !attachment.VisibleToClient)
            throw new PortalException("Attachment not found.", 404);
        var stream = await files.OpenAsync(attachment.FileKey, ct) ?? throw new PortalException("The file is no longer available.", 404);
        return (stream, attachment.FileName, attachment.ContentType);
    }

    // ---- helpers -------------------------------------------------------------------------------------------------

    private async Task<InvoiceAttachment> AttachmentAsync(Actor actor, Guid id, CancellationToken ct) =>
        await db.InvoiceAttachments.FirstOrDefaultAsync(a => a.Id == id && a.AgencyId == actor.AgencyId, ct) ?? throw new PortalException("Attachment not found.", 404);

    private async Task<Invoice> AgencyInvoiceAsync(Actor actor, Guid id, CancellationToken ct) =>
        await db.Invoices.FirstOrDefaultAsync(i => i.Id == id && i.AgencyId == actor.AgencyId, ct) ?? throw new PortalException("Invoice not found.", 404);

    /// <summary>Agency staff with billing view, or a client user allowed to download invoices, on an invoice made visible to them.</summary>
    private async Task<Invoice> ReadableInvoiceAsync(Actor actor, Guid id, CancellationToken ct)
    {
        if (actor.IsAgency)
        {
            BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
            return await AgencyInvoiceAsync(actor, id, ct);
        }

        if (actor.ClientId is null)
            throw new PortalException("Forbidden.", 403);
        ClientScope.Require(actor, Permissions.InvoicesDownload);
        if (!await db.ModuleSwitches.AnyAsync(m => m.ClientId == actor.ClientId && m.Module == PortalModule.Invoicing && m.Enabled, ct))
            throw new PortalException("Invoices are not enabled for your company.", 403);
        var invoice = await db.Invoices.FirstOrDefaultAsync(i => i.Id == id && i.ClientId == actor.ClientId && i.AgencyId == actor.AgencyId, ct);
        if (invoice is null || !invoice.ShowInPortal || invoice.Status is not (InvoiceStatus.Approved or InvoiceStatus.Issued))
            throw new PortalException("Invoice not found.", 404);
        return invoice;
    }

    private static string Title(string? title, string fallback)
    {
        var t = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(fallback) : title.Trim();
        if (string.IsNullOrWhiteSpace(t))
            t = "Attachment";
        return t.Length <= 200 ? t : t[..200];
    }

    private static InvoiceAttachmentDto Map(InvoiceAttachment a) =>
        new(a.Id, a.InvoiceId, a.Category, a.Title, a.FileName, a.ContentType, a.SizeBytes, a.SortOrder, a.IncludeInPacket, a.VisibleToClient, a.UploadedBy, a.UploadedAt);
}
