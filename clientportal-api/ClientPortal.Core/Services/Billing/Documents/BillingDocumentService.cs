using System.Text.Json;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Security;
using ClientPortal.Core.Services.Billing.Formats;
using ClientPortal.Core.Services.Billing.Pricing;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services.Billing.Documents;

/// <summary>Lays out a format-priced invoice as a document: the format's sections in order, built from the frozen pricing and time logs.</summary>
public static class BillingDocumentBuilder
{
    public static BillingDocument Build(
        InvoiceFormatSnapshot format, PricedResult result, IReadOnlyList<AttendanceSnapshotRow> rows, DocumentHeader header, string? preparedBy, string? approvedBy,
        IReadOnlyList<AnnexRef> annexes, bool forClient)
    {
        var ctx = new SectionContext(format, result, rows, header, preparedBy, approvedBy, annexes);
        var sections = format.Sections
            .Where(s => !forClient || s.ClientVisible)
            .Where(s => SectionBuilders.All.ContainsKey(s.Type))
            .Select(s => SectionBuilders.All[s.Type].Build(ctx, s))
            .Where(s => s.Pages.Count > 0)
            .ToList();
        var appended = format.Sections.Any(s => s.Type == SectionTypes.UploadedAnnexes && (!forClient || s.ClientVisible)) ? annexes : [];
        return new BillingDocument(header, sections, appended);
    }
}

/// <summary>Draws a billing document (and appends its uploaded annexes) as one PDF.</summary>
public interface IPacketRenderer
{
    byte[] Render(BillingDocument document, IReadOnlyList<AnnexFile> annexes, byte[]? logo);
}

public sealed record AnnexFile(AnnexRef Ref, byte[] Content);

public interface IBillingDocumentService
{
    Task<BillingDocument> DocumentAsync(Actor actor, Guid invoiceId, CancellationToken ct = default);
    Task<(byte[] Content, string FileName)> PacketPdfAsync(Actor actor, Guid invoiceId, CancellationToken ct = default);
}

/// <summary>
/// The billing packet of an invoice priced with a billing format, as data (for the screen and the Excel export) or as a PDF. Agency staff
/// with billing view see every section and attachment; client users see the sections and attachments marked visible, on invoices they can see.
/// </summary>
public sealed class BillingDocumentService(IPortalDb db, IFileStore files, IPacketRenderer renderer) : IBillingDocumentService
{
    public async Task<BillingDocument> DocumentAsync(Actor actor, Guid invoiceId, CancellationToken ct = default) =>
        (await LoadAsync(actor, invoiceId, ct)).Document;

    public async Task<(byte[] Content, string FileName)> PacketPdfAsync(Actor actor, Guid invoiceId, CancellationToken ct = default)
    {
        var (document, invoice, logo) = await LoadAsync(actor, invoiceId, ct);
        var annexes = new List<AnnexFile>();
        foreach (var annex in document.Annexes)
        {
            var key = await db.InvoiceAttachments.Where(a => a.Id == annex.Id).Select(a => a.FileKey).FirstAsync(ct);
            await using var stream = await files.OpenAsync(key, ct);
            if (stream is null)
                continue;
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            annexes.Add(new AnnexFile(annex, buffer.ToArray()));
        }

        var name = $"billing-{(invoice.ReferenceNo ?? "ref")}-{(invoice.Number ?? "draft")}.pdf";
        return (renderer.Render(document, annexes, logo), string.Concat(name.Split(Path.GetInvalidFileNameChars())));
    }

    private async Task<(BillingDocument Document, Invoice Invoice, byte[]? Logo)> LoadAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var invoice = await ReadableAsync(actor, id, ct);
        var computation = InvoiceComputation.FromJson(invoice.Computation);
        var format = string.IsNullOrWhiteSpace(invoice.FormatSnapshot) ? null : JsonSerializer.Deserialize<InvoiceFormatSnapshot>(invoice.FormatSnapshot, FormatDocument.Json);
        if (computation is null || format is null)
            throw new PortalException("This invoice was not priced with a billing format. Use the printable version.", 404);

        var client = await db.Clients.FirstAsync(c => c.Id == invoice.ClientId, ct);
        var profile = await db.BillingProfiles.FirstOrDefaultAsync(p => p.ClientId == invoice.ClientId, ct);
        var branding = await db.AgencyBrandings.FirstOrDefaultAsync(b => b.AgencyId == invoice.AgencyId, ct);
        var snapshot = await db.InvoiceSnapshots.FirstOrDefaultAsync(s => s.InvoiceId == invoice.Id, ct);
        var rows = snapshot is null ? [] : JsonSerializer.Deserialize<List<AttendanceSnapshotRow>>(snapshot.Content, FormatDocument.Json) ?? [];

        var forClient = !actor.IsAgency;
        var annexQuery = db.InvoiceAttachments.Where(a => a.InvoiceId == invoice.Id && a.IncludeInPacket);
        if (forClient)
            annexQuery = annexQuery.Where(a => a.VisibleToClient);
        var annexes = (await annexQuery.OrderBy(a => a.SortOrder).ThenBy(a => a.UploadedAt).ToListAsync(ct))
            .Select(a => new AnnexRef(a.Id, a.Title, a.FileName, a.ContentType)).ToList();

        var header = new DocumentHeader(branding?.Name ?? string.Empty, format.Title, profile?.LegalName is { Length: > 0 } legal ? legal : client.Name, profile?.Address,
            profile?.Tin, format.ScopeLabel, invoice.ReferenceNo, invoice.Number, invoice.InvoiceDate, invoice.PeriodFrom, invoice.PeriodTo, invoice.Status.ToString());
        var result = computation.Result;
        var document = BillingDocumentBuilder.Build(format, result, rows, header, invoice.CreatedBy, invoice.ApprovedBy, annexes, forClient);
        return (document, invoice, branding?.Logo);
    }

    private async Task<Invoice> ReadableAsync(Actor actor, Guid id, CancellationToken ct)
    {
        if (actor.IsAgency)
        {
            BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
            return await db.Invoices.FirstOrDefaultAsync(i => i.Id == id && i.AgencyId == actor.AgencyId, ct) ?? throw new PortalException("Invoice not found.", 404);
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
}
