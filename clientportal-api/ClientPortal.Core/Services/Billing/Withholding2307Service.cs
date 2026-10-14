using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClientPortal.Core.Services.Billing;

public interface IWithholding2307Service
{
    Task<IReadOnlyList<Cert2307Dto>> ListAsync(Actor actor, Guid? clientId, Guid? invoiceId, CancellationToken ct = default);
    Task<Cert2307Dto> UploadAsync(Actor actor, Upload2307Request request, UploadedFile file, CancellationToken ct = default);
    Task<(Stream Content, string FileName, string ContentType)> OpenFileAsync(Actor actor, Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<HistoryEntry>> InvoiceHistoryAsync(Actor actor, Guid invoiceId, CancellationToken ct = default);
}

/// <summary>Tracks the BIR Form 2307 certificates clients hand over for tax they withheld, matched to the invoice they belong to.</summary>
public sealed class Withholding2307Service(IPortalDb db, IFileStore files, IActivityRecorder activity, IOptions<PortalSettings> options, TimeProvider clock) : IWithholding2307Service
{
    public async Task<IReadOnlyList<Cert2307Dto>> ListAsync(Actor actor, Guid? clientId, Guid? invoiceId, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        var q = db.Withholding2307s.Where(c => c.AgencyId == actor.AgencyId);
        if (clientId is { } client) q = q.Where(c => c.ClientId == client);
        if (invoiceId is { } invoice) q = q.Where(c => c.InvoiceId == invoice);
        var rows = await q.OrderByDescending(c => c.ReceivedDate).Take(500).ToListAsync(ct);
        var ids = rows.Select(r => r.InvoiceId).Distinct().ToList();
        var numbers = await db.Invoices.Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Number ?? "—", ct);
        return rows.Select(r => new Cert2307Dto(r.Id, r.InvoiceId, numbers.GetValueOrDefault(r.InvoiceId, "—"), r.AmountWithheld, r.ReceivedDate, r.Reference, r.FileName, r.UploadedBy)).ToList();
    }

    public async Task<Cert2307Dto> UploadAsync(Actor actor, Upload2307Request request, UploadedFile file, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var invoice = await db.Invoices.FirstOrDefaultAsync(i => i.Id == request.InvoiceId && i.AgencyId == actor.AgencyId, ct) ?? throw new PortalException("Invoice not found.", 404);
        if (invoice.Status is InvoiceStatus.Draft or InvoiceStatus.ForReview or InvoiceStatus.Voided)
            throw new PortalException("A certificate can only be matched to an approved or issued invoice.", 409);
        if (request.AmountWithheld <= 0)
            throw new PortalException("Enter the amount of tax withheld.");

        var checkedFile = FileGuard.Validate(file.Content, options.Value.MaxUploadBytes);
        var key = FileGuard.NewKey(invoice.AgencyId, invoice.ClientId, "2307", checkedFile.Extension);
        await files.SaveAsync(key, new MemoryStream(file.Content), checkedFile.ContentType, ct);

        var now = clock.GetUtcNow().UtcDateTime;
        var cert = new Withholding2307
        {
            AgencyId = invoice.AgencyId, ClientId = invoice.ClientId, InvoiceId = invoice.Id, AmountWithheld = BillingCalculator.Money(request.AmountWithheld),
            ReceivedDate = request.ReceivedDate, Reference = request.Reference?.Trim(), FileKey = key, FileName = FileGuard.DisplayName(file.FileName, "2307" + checkedFile.Extension),
            FileContentType = checkedFile.ContentType, UploadedBy = actor.Name, CreatedAt = now, UpdatedAt = now,
        };
        db.Withholding2307s.Add(cert);
        activity.Record(invoice.AgencyId, invoice.ClientId, actor.UserId, "form2307.received", "form2307", $"{invoice.Number} {cert.AmountWithheld:N2}", entityId: invoice.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return new Cert2307Dto(cert.Id, invoice.Id, invoice.Number ?? "—", cert.AmountWithheld, cert.ReceivedDate, cert.Reference, cert.FileName, cert.UploadedBy);
    }

    public async Task<(Stream Content, string FileName, string ContentType)> OpenFileAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        var cert = await db.Withholding2307s.FirstOrDefaultAsync(c => c.Id == id && c.AgencyId == actor.AgencyId, ct) ?? throw new PortalException("Certificate not found.", 404);
        var stream = await files.OpenAsync(cert.FileKey, ct) ?? throw new PortalException("The file is no longer available.", 404);
        return (stream, cert.FileName, cert.FileContentType);
    }

    /// <summary>Who changed an invoice, when and what: its own actions plus its payments' memos, disputes and certificates.</summary>
    public async Task<IReadOnlyList<HistoryEntry>> InvoiceHistoryAsync(Actor actor, Guid invoiceId, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        if (!await db.Invoices.AnyAsync(i => i.Id == invoiceId && i.AgencyId == actor.AgencyId, ct))
            throw new PortalException("Invoice not found.", 404);

        var rows = await db.Activity.Where(a => a.AgencyId == actor.AgencyId && a.EntityId == invoiceId).OrderBy(a => a.At).ToListAsync(ct);
        return rows.Select(r => new HistoryEntry(r.At, r.ActorName, r.Action, r.Detail)).ToList();
    }
}
