using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Core.Services.Billing.Formats;
using ClientPortal.Core.Services.Billing.Pricing;
using ClientPortal.Core.Services.Dtr;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClientPortal.Core.Services.Billing;

public interface IInvoiceService
{
    // Agency side
    Task<InvoicePage> ListAsync(Actor actor, InvoiceQuery query, CancellationToken ct = default);
    Task<InvoiceDetailDto> GetAsync(Actor actor, Guid id, CancellationToken ct = default);
    Task<InvoiceDetailDto> GenerateAsync(Actor actor, GenerateInvoiceRequest request, CancellationToken ct = default);
    Task<InvoiceDetailDto> UploadAsync(Actor actor, UploadInvoiceRequest request, UploadedFile file, CancellationToken ct = default);
    Task<InvoiceDetailDto> ReplaceFileAsync(Actor actor, Guid id, UploadedFile file, CancellationToken ct = default);
    Task<InvoiceDetailDto> AddAdjustmentAsync(Actor actor, Guid id, AdjustmentRequest request, CancellationToken ct = default);
    Task<InvoiceDetailDto> RemoveAdjustmentAsync(Actor actor, Guid id, Guid lineId, CancellationToken ct = default);
    Task<InvoiceDetailDto> SetDeliveryAsync(Actor actor, Guid id, DeliveryRequest request, CancellationToken ct = default);
    Task<InvoiceDetailDto> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default);
    Task<InvoiceDetailDto> ApproveAsync(Actor actor, Guid id, CancellationToken ct = default);
    Task<InvoiceDetailDto> IssueAsync(Actor actor, Guid id, CancellationToken ct = default);
    Task<InvoiceDetailDto> ResendAsync(Actor actor, Guid id, SendInvoiceRequest request, CancellationToken ct = default);
    Task<InvoiceDetailDto> VoidAsync(Actor actor, Guid id, string reason, CancellationToken ct = default);
    Task<InvoiceDetailDto> SetNumberAsync(Actor actor, Guid id, string number, CancellationToken ct = default);
    Task<InvoiceComputationDto> ComputationAsync(Actor actor, Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<InvoiceTimeLogDto>> TimeLogsAsync(Actor actor, Guid id, CancellationToken ct = default);

    // Shared by both audiences (each applies its own visibility rules)
    Task<(Stream Content, string FileName, string ContentType)> OpenFileAsync(Actor actor, Guid id, CancellationToken ct = default);
    Task<string> DtrSummaryCsvAsync(Actor actor, Guid id, CancellationToken ct = default);
    Task<string> PrintableAsync(Actor actor, Guid id, CancellationToken ct = default);

    // Client side
    Task<InvoicePage> PortalListAsync(Actor actor, int page, int pageSize, CancellationToken ct = default);
    Task<InvoiceDetailDto> PortalGetAsync(Actor actor, Guid id, CancellationToken ct = default);
    Task<ClientBalanceDto> PortalBalanceAsync(Actor actor, CancellationToken ct = default);
}

/// <summary>
/// The invoice life cycle: prepared (generated from verified time logs, uploaded, or pushed by another system), reviewed, approved
/// (locked, numbered, DTR summary frozen), issued (emailed or kept as a record) and, if needed, voided. Agency actions check their own
/// billing permission; client users only ever see approved or issued invoices of their own company that were made visible to them.
/// </summary>
public sealed class InvoiceService(
    IPortalDb db,
    IFileStore files,
    IInvoiceMailer mailer,
    IActivityRecorder activity,
    IOptions<PortalSettings> options,
    TimeProvider clock,
    INotificationService? notifications = null,
    IBillingEngine? engine = null) : IInvoiceService
{
    private readonly PortalSettings _s = options.Value;
    private readonly IBillingEngine _engine = engine ?? BillingEngine.Default;

    // ---- reading (agency) ----------------------------------------------------------------------------------------

    public async Task<InvoicePage> ListAsync(Actor actor, InvoiceQuery query, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        var q = db.Invoices.Where(i => i.AgencyId == actor.AgencyId);
        if (query.ClientId is { } clientId) q = q.Where(i => i.ClientId == clientId);
        if (query.Status is { } status) q = q.Where(i => i.Status == status);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            q = q.Where(i => i.Number != null && i.Number.Contains(term));
        }

        return await PageAsync(q, query.Page, query.PageSize, ct);
    }

    public async Task<InvoiceDetailDto> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        return await DetailAsync(await LoadAsync(actor, id, ct), includeDeliveries: true, ct);
    }

    // ---- preparing -----------------------------------------------------------------------------------------------

    public async Task<InvoiceDetailDto> GenerateAsync(Actor actor, GenerateInvoiceRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var client = await ClientScope.ResolveAsync(db, actor, request.ClientId, ct);
        if (request.To < request.From)
            throw new PortalException("The end date is before the start date.");
        if (request.To.DayNumber - request.From.DayNumber > 93)
            throw new PortalException("Choose a billing period of at most 93 days.");

        var profile = await db.BillingProfiles.FirstOrDefaultAsync(p => p.ClientId == client.Id, ct)
                      ?? throw new PortalException("Set up this client's billing profile before generating an invoice.", 409);
        if (request.SiteId is { } siteId && !await db.Sites.AnyAsync(s => s.Id == siteId && s.ClientId == client.Id, ct))
            throw new PortalException("Site not found.", 404);

        var logs = db.DtrRecords.Where(r => r.ClientId == client.Id && r.WorkDate >= request.From && r.WorkDate <= request.To);
        if (request.SiteId is { } only) logs = logs.Where(r => r.SiteId == only);
        var records = await logs.ToListAsync(ct);
        if (records.Count == 0)
            throw new PortalException("There are no time logs in this period to bill.", 409);

        var pending = records.Count(r => r.Status == DtrStatus.Pending);
        if (pending > 0)
            throw new PortalException($"{pending} time log(s) in this period are not verified yet. Verify the period first.", 409);
        var unsigned = records.Count(r => r.Status != DtrStatus.SignedOff);
        if (profile.RequireClientSignOff && unsigned > 0)
            throw new PortalException($"{unsigned} time log(s) are waiting for the client's sign-off.", 409);

        var overlaps = await db.Invoices.AnyAsync(i => i.ClientId == client.Id && i.Source == InvoiceSource.Generated && i.Status != InvoiceStatus.Voided
                                                      && i.PeriodFrom <= request.To && i.PeriodTo >= request.From
                                                      && (i.SiteId == null || request.SiteId == null || i.SiteId == request.SiteId), ct);
        if (overlaps)
            throw new PortalException("An invoice already covers part of this period. Void it first if it has to be replaced.", 409);

        var siteIds = records.Select(r => r.SiteId).Distinct().ToList();
        var siteNames = await db.Sites.Where(s => siteIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var rates = await db.ContractRates.Where(r => r.ClientId == client.Id).ToListAsync(ct);
        var billable = records.Select(r => new BillableRecord(r.SiteId, siteNames.GetValueOrDefault(r.SiteId, "Site"), r.ShiftName, r.WorkDate,
            r.RegularHours, r.OvertimeHours, r.NightDiffHours, r.HolidayHours)).ToList();
        var result = BillingCalculator.Calculate(profile, rates, billable);
        if (result.Lines.Count == 0)
            throw new PortalException("The time logs in this period contain no billable hours.", 409);

        var now = Now();
        var today = LocalClock.Today(clock);
        var invoice = new Invoice
        {
            AgencyId = client.AgencyId, ClientId = client.Id, Source = InvoiceSource.Generated, Status = InvoiceStatus.Draft,
            Delivery = profile.DefaultDelivery, ShowInPortal = profile.ShowInPortalByDefault, PeriodFrom = request.From, PeriodTo = request.To, SiteId = request.SiteId,
            InvoiceDate = today, DueDate = today.AddDays(profile.PaymentTermsDays), Subtotal = result.Subtotal, VatAmount = result.VatAmount, Total = result.Total,
            WithholdingExpected = result.WithholdingExpected, Notes = request.Notes?.Trim(), CreatedBy = actor.Name, CreatedByUserId = actor.UserId, CreatedAt = now, UpdatedAt = now,
        };
        db.Invoices.Add(invoice);
        var order = 0;
        foreach (var line in result.Lines)
        {
            db.InvoiceLines.Add(new InvoiceLine
            {
                AgencyId = client.AgencyId, InvoiceId = invoice.Id, SortOrder = order++, Kind = line.Kind, Description = line.Description, SiteId = line.SiteId,
                ShiftName = line.ShiftName, Quantity = line.Quantity, UnitRate = line.UnitRate, Amount = line.Amount, CreatedAt = now, UpdatedAt = now,
            });
        }

        activity.Record(client.AgencyId, client.Id, actor.UserId, "invoice.generated", "invoice", $"{request.From:yyyy-MM-dd}..{request.To:yyyy-MM-dd} total {result.Total:N2}", entityId: invoice.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(invoice, false, ct);
    }

    public async Task<InvoiceDetailDto> UploadAsync(Actor actor, UploadInvoiceRequest request, UploadedFile file, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var client = await ClientScope.ResolveAsync(db, actor, request.ClientId, ct);

        var number = (request.Number ?? string.Empty).Trim();
        if (number.Length is 0 or > 60)
            throw new PortalException("Enter the invoice number (up to 60 characters).");
        if (request.Subtotal <= 0 || request.VatAmount < 0)
            throw new PortalException("Enter the amount before VAT, and the VAT amount.");
        if (request.DueDate < request.InvoiceDate)
            throw new PortalException("The due date is before the invoice date.");
        if (request.PeriodTo < request.PeriodFrom)
            throw new PortalException("The period end is before its start.");
        if (await db.Invoices.AnyAsync(i => i.AgencyId == actor.AgencyId && i.Number == number, ct))
            throw new PortalException($"Invoice number '{number}' is already recorded.", 409);

        var checkedFile = FileGuard.Validate(file.Content, _s.MaxUploadBytes);
        var profile = await db.BillingProfiles.FirstOrDefaultAsync(p => p.ClientId == client.Id, ct);
        var key = FileGuard.NewKey(client.AgencyId, client.Id, "invoices", checkedFile.Extension);
        await files.SaveAsync(key, new MemoryStream(file.Content), checkedFile.ContentType, ct);

        var now = Now();
        var invoice = new Invoice
        {
            AgencyId = client.AgencyId, ClientId = client.Id, Number = number, Source = InvoiceSource.Uploaded, Status = InvoiceStatus.Draft,
            Delivery = profile?.DefaultDelivery ?? DeliveryMode.Email, ShowInPortal = profile?.ShowInPortalByDefault ?? true,
            PeriodFrom = request.PeriodFrom, PeriodTo = request.PeriodTo, InvoiceDate = request.InvoiceDate, DueDate = request.DueDate,
            Subtotal = request.Subtotal, VatAmount = request.VatAmount, Total = request.Subtotal + request.VatAmount,
            WithholdingExpected = BillingCalculator.Money(request.Subtotal * (profile?.WithholdingRate ?? 0)), Notes = request.Notes?.Trim(),
            FileKey = key, FileName = FileGuard.DisplayName(file.FileName, "invoice" + checkedFile.Extension), FileContentType = checkedFile.ContentType,
            CreatedBy = actor.Name, CreatedByUserId = actor.UserId, CreatedAt = now, UpdatedAt = now,
        };
        db.Invoices.Add(invoice);
        activity.Record(client.AgencyId, client.Id, actor.UserId, "invoice.uploaded", "invoice", $"{number} total {invoice.Total:N2}", entityId: invoice.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(invoice, false, ct);
    }

    public async Task<InvoiceDetailDto> ReplaceFileAsync(Actor actor, Guid id, UploadedFile file, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var invoice = await LoadAsync(actor, id, ct);
        if (invoice.Source != InvoiceSource.Uploaded)
            throw new PortalException("Only an uploaded invoice has a file to replace.", 409);
        RequireEditable(invoice);

        var checkedFile = FileGuard.Validate(file.Content, _s.MaxUploadBytes);
        var key = FileGuard.NewKey(invoice.AgencyId, invoice.ClientId, "invoices", checkedFile.Extension);
        await files.SaveAsync(key, new MemoryStream(file.Content), checkedFile.ContentType, ct);

        var now = Now();
        if (invoice.FileKey is not null)
        {
            db.InvoiceFileVersions.Add(new InvoiceFileVersion
            {
                AgencyId = invoice.AgencyId, InvoiceId = invoice.Id, FileKey = invoice.FileKey, FileName = invoice.FileName ?? string.Empty,
                ReplacedBy = actor.Name, ReplacedAt = now, CreatedAt = now, UpdatedAt = now,
            });
        }
        invoice.FileKey = key;
        invoice.FileName = FileGuard.DisplayName(file.FileName, "invoice" + checkedFile.Extension);
        invoice.FileContentType = checkedFile.ContentType;
        invoice.UpdatedAt = now;
        activity.Record(invoice.AgencyId, invoice.ClientId, actor.UserId, "invoice.file-replaced", "invoice", invoice.Number, entityId: invoice.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(invoice, false, ct);
    }

    public async Task<InvoiceDetailDto> AddAdjustmentAsync(Actor actor, Guid id, AdjustmentRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var invoice = await LoadAsync(actor, id, ct);
        RequireEditable(invoice);
        if (invoice.Source != InvoiceSource.Generated)
            throw new PortalException("Adjustments apply to generated invoices. For an uploaded invoice, upload the corrected file.", 409);
        var reason = (request.Reason ?? string.Empty).Trim();
        var description = (request.Description ?? string.Empty).Trim();
        if (reason.Length < 3)
            throw new PortalException("Give a reason for the adjustment.");
        if (description.Length == 0 || request.Amount == 0)
            throw new PortalException("Describe the adjustment and enter its amount.");

        var now = Now();
        var next = invoice.Lines.Count == 0 ? 0 : invoice.Lines.Max(l => l.SortOrder) + 1;
        var line = new InvoiceLine
        {
            AgencyId = invoice.AgencyId, InvoiceId = invoice.Id, SortOrder = next, Kind = InvoiceLineKind.Adjustment, Description = description[..Math.Min(description.Length, 300)],
            Quantity = 1, UnitRate = BillingCalculator.Money(request.Amount), Amount = BillingCalculator.Money(request.Amount), Reason = reason, CreatedAt = now, UpdatedAt = now,
        };
        db.InvoiceLines.Add(line);
        await RecalculateAsync(invoice, now, ct);
        activity.Record(invoice.AgencyId, invoice.ClientId, actor.UserId, "invoice.adjusted", "invoice", $"{request.Amount:N2}: {reason}", entityId: invoice.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(invoice, false, ct);
    }

    public async Task<InvoiceDetailDto> RemoveAdjustmentAsync(Actor actor, Guid id, Guid lineId, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var invoice = await LoadAsync(actor, id, ct);
        RequireEditable(invoice);
        var line = invoice.Lines.FirstOrDefault(l => l.Id == lineId && l.Kind == InvoiceLineKind.Adjustment)
                   ?? throw new PortalException("Adjustment not found.", 404);

        db.InvoiceLines.Remove(line);
        invoice.Lines.Remove(line);
        // A next-cycle adjustment billed here (its line carries the adjustment's id) waits for the next run again.
        await InvoiceVoiding.ReleaseAdjustmentsAsync(db, invoice.Id, line.Id, Now(), ct);
        await RecalculateAsync(invoice, Now(), ct);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(invoice, false, ct);
    }

    public async Task<InvoiceDetailDto> SetDeliveryAsync(Actor actor, Guid id, DeliveryRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var invoice = await LoadAsync(actor, id, ct);
        if (invoice.Status is InvoiceStatus.Issued or InvoiceStatus.Voided)
            throw new PortalException("Delivery can only be changed before the invoice is issued. After that, it can only be sent again.", 409);

        invoice.Delivery = request.Mode;
        invoice.ShowInPortal = request.ShowInPortal;
        invoice.UpdatedAt = Now();
        activity.Record(invoice.AgencyId, invoice.ClientId, actor.UserId, "invoice.delivery-set", "invoice", $"{request.Mode}, portal={request.ShowInPortal}", entityId: invoice.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(invoice, false, ct);
    }

    // ---- workflow ------------------------------------------------------------------------------------------------

    public async Task<InvoiceDetailDto> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var invoice = await LoadAsync(actor, id, ct);
        if (invoice.Status != InvoiceStatus.Draft)
            throw new PortalException("Only a draft can be sent for review.", 409);
        if (invoice.Source == InvoiceSource.Generated && invoice.Lines.Count == 0)
            throw new PortalException("The invoice has no lines.", 409);
        if (invoice.Source == InvoiceSource.Uploaded && invoice.FileKey is null)
            throw new PortalException("Attach the invoice file first.", 409);

        var now = Now();
        invoice.Status = InvoiceStatus.ForReview;
        invoice.SubmittedBy = actor.Name;
        invoice.SubmittedAt = now;
        invoice.UpdatedAt = now;
        activity.Record(invoice.AgencyId, invoice.ClientId, actor.UserId, "invoice.submitted", "invoice", invoice.Number, entityId: invoice.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(invoice, false, ct);
    }

    public async Task<InvoiceDetailDto> ApproveAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingApprove);

        // Two approvals racing for the next number: the loser's save fails on the sequence's concurrency token, and it tries again.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await ApproveOnceAsync(actor, id, ct);
            }
            catch (DbUpdateException) when (attempt < 4)
            {
                db.ResetTracking();
            }
        }
    }

    private async Task<InvoiceDetailDto> ApproveOnceAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var invoice = await LoadAsync(actor, id, ct);
        if (invoice.Status != InvoiceStatus.ForReview)
            throw new PortalException("Only an invoice under review can be approved.", 409);
        if (_s.RequireSecondApprover && actor.UserId is not null && actor.UserId == invoice.CreatedByUserId)
            throw new PortalException("A second person must approve an invoice you prepared.", 403);

        var now = Now();
        var profile = await db.BillingProfiles.FirstOrDefaultAsync(p => p.ClientId == invoice.ClientId, ct);

        if (invoice.Number is null)
            invoice.Number = await NextNumberAsync(invoice, now, ct);

        if (profile?.AttachDtrSummary ?? true)
            await FreezeDtrSummaryAsync(invoice, now, ct);

        invoice.Status = InvoiceStatus.Approved;
        invoice.ApprovedBy = actor.Name;
        invoice.ApprovedAt = now;
        invoice.UpdatedAt = now;
        activity.Record(invoice.AgencyId, invoice.ClientId, actor.UserId, "invoice.approved", "invoice", invoice.Number, entityId: invoice.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(invoice, false, ct);
    }

    public async Task<InvoiceDetailDto> IssueAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingIssue);
        var invoice = await LoadAsync(actor, id, ct);
        if (invoice.Status != InvoiceStatus.Approved)
            throw new PortalException("Only an approved invoice can be issued.", 409);

        var now = Now();
        var profile = await db.BillingProfiles.FirstOrDefaultAsync(p => p.ClientId == invoice.ClientId, ct);
        if (invoice.Source == InvoiceSource.Generated)
        {
            // Payment terms run from the day the invoice is actually issued.
            invoice.InvoiceDate = LocalClock.Today(clock);
            invoice.DueDate = invoice.InvoiceDate.AddDays(profile?.PaymentTermsDays ?? 30);
        }

        invoice.Status = InvoiceStatus.Issued;
        invoice.IssuedBy = actor.Name;
        invoice.IssuedAt = now;
        invoice.UpdatedAt = now;

        if (invoice.Delivery == DeliveryMode.Email)
        {
            var client = await db.Clients.FirstAsync(c => c.Id == invoice.ClientId, ct);
            await mailer.SendAsync(invoice, profile, client.Name, [], actor.Name, ct);
        }

        activity.Record(invoice.AgencyId, invoice.ClientId, actor.UserId, "invoice.issued", "invoice", $"{invoice.Number} {invoice.Delivery}", entityId: invoice.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);

        // The client's people see it on the bell (and live, if they have the portal open) when it is theirs to see.
        if (notifications is not null && invoice.ShowInPortal)
            await notifications.NotifyClientAsync(
                invoice.AgencyId, invoice.ClientId, "invoice.issued", $"Invoice {invoice.Number} was issued", $"Total {invoice.Total:N2}, due {invoice.DueDate:MMM d, yyyy}.",
                $"/invoices/{invoice.Id}", Permissions.InvoicesView, invoice.Id, ct);
        return await DetailAsync(invoice, true, ct);
    }

    public async Task<InvoiceDetailDto> ResendAsync(Actor actor, Guid id, SendInvoiceRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingIssue);
        var invoice = await LoadAsync(actor, id, ct);
        if (invoice.Status != InvoiceStatus.Issued || invoice.Delivery != DeliveryMode.Email)
            throw new PortalException("Only an issued invoice set to be emailed can be sent again.", 409);

        var extra = (request.ExtraEmails ?? []).Select(e => e.Trim().ToLowerInvariant()).Where(e => e.Length > 0).ToList();
        if (extra.Any(e => !e.Contains('@') || e.Length > 254))
            throw new PortalException("One of the extra email addresses is not valid.");

        var profile = await db.BillingProfiles.FirstOrDefaultAsync(p => p.ClientId == invoice.ClientId, ct);
        var client = await db.Clients.FirstAsync(c => c.Id == invoice.ClientId, ct);
        await mailer.SendAsync(invoice, profile, client.Name, extra, actor.Name, ct);
        activity.Record(invoice.AgencyId, invoice.ClientId, actor.UserId, "invoice.resent", "invoice", invoice.Number, entityId: invoice.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(invoice, true, ct);
    }

    public async Task<InvoiceDetailDto> VoidAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingApprove);
        var invoice = await LoadAsync(actor, id, ct);
        reason = (reason ?? string.Empty).Trim();
        if (reason.Length < 3)
            throw new PortalException("Give a reason for voiding the invoice.");

        // The number stays on record as voided; it is never reused or deleted.
        await InvoiceVoiding.VoidAsync(db, invoice, reason, actor.Name, Now(), ct);
        activity.Record(invoice.AgencyId, invoice.ClientId, actor.UserId, "invoice.voided", "invoice", $"{invoice.Number}: {reason}", entityId: invoice.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(invoice, true, ct);
    }

    /// <summary>Types the number of an invoice whose series is manual (a BIR-registered booklet), before it is approved.</summary>
    public async Task<InvoiceDetailDto> SetNumberAsync(Actor actor, Guid id, string number, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var invoice = await LoadAsync(actor, id, ct);
        RequireEditable(invoice);
        if (invoice.Source != InvoiceSource.Generated)
            throw new PortalException("An uploaded or pushed invoice keeps the number it came with.", 409);
        number = (number ?? string.Empty).Trim();
        if (number.Length is 0 or > 60)
            throw new PortalException("Enter the invoice number (up to 60 characters).");
        if (await db.Invoices.AnyAsync(i => i.AgencyId == actor.AgencyId && i.Number == number && i.Id != invoice.Id, ct))
            throw new PortalException($"Invoice number '{number}' is already used.", 409);

        invoice.Number = number;
        invoice.UpdatedAt = Now();
        activity.Record(invoice.AgencyId, invoice.ClientId, actor.UserId, "invoice.number-set", "invoice", number, entityId: invoice.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(invoice, false, ct);
    }

    public async Task<InvoiceComputationDto> ComputationAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        var invoice = await LoadReadableAsync(actor, id, ct);
        var computation = InvoiceComputation.FromJson(invoice.Computation);
        var snapshot = string.IsNullOrWhiteSpace(invoice.FormatSnapshot)
            ? null
            : System.Text.Json.JsonSerializer.Deserialize<InvoiceFormatSnapshot>(invoice.FormatSnapshot, FormatDocument.Json);
        if (computation is null || snapshot is null)
            throw new PortalException("This invoice was not priced with a billing format.", 404);
        return new InvoiceComputationDto(invoice.Id, invoice.Number, invoice.ReferenceNo, snapshot, computation.Result);
    }

    /// <summary>The time logs a format-priced invoice was billed from, as frozen when it was generated (for disputing one of them).</summary>
    public async Task<IReadOnlyList<InvoiceTimeLogDto>> TimeLogsAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        var invoice = await LoadReadableAsync(actor, id, ct);
        if (invoice.ArrangementId is null)
            return [];
        var snapshot = await db.InvoiceSnapshots.FirstOrDefaultAsync(s => s.InvoiceId == invoice.Id, ct);
        if (snapshot is null)
            return [];
        var rows = System.Text.Json.JsonSerializer.Deserialize<List<Documents.AttendanceSnapshotRow>>(snapshot.Content, FormatDocument.Json) ?? [];
        return rows.Where(r => r.RecordId != Guid.Empty)
            .OrderBy(r => r.Date).ThenBy(r => r.Guard)
            .Select(r => new InvoiceTimeLogDto(r.RecordId, r.Date, r.Guard, r.Shift, r.Site, r.Regular, r.Overtime, r.LateMinutes))
            .ToList();
    }

    /// <summary>
    /// The number taken on approval: from the arrangement's series (a manual series needs the number typed first), otherwise from the
    /// agency's default invoice sequence.
    /// </summary>
    private async Task<string> NextNumberAsync(Invoice invoice, DateTime now, CancellationToken ct)
    {
        var today = LocalClock.Today(clock);
        if (invoice.ArrangementId is { } arrangementId)
        {
            var seriesId = await db.Arrangements.Where(a => a.Id == arrangementId).Select(a => a.NumberSeriesId).FirstOrDefaultAsync(ct);
            if (seriesId is { } sid)
            {
                var mode = await db.NumberSeries.Where(s => s.Id == sid).Select(s => (NumberingMode?)s.Mode).FirstOrDefaultAsync(ct);
                if (mode == NumberingMode.Manual)
                    throw new PortalException("This invoice's numbering series is manual: enter the invoice number before approving.", 409);
                var number = await NumberAllocator.NextAsync(db, sid, invoice.AgencyId, today, now, ct);
                if (await db.Invoices.AnyAsync(i => i.AgencyId == invoice.AgencyId && i.Number == number, ct))
                    throw new PortalException($"Number {number} is already used. Move the series' next number past it.", 409);
                return number;
            }
        }
        return await InvoiceNumbering.NextAsync(db, invoice.AgencyId, _s.InvoicePrefix, today.Year, now, ct);
    }

    // ---- files and documents -------------------------------------------------------------------------------------

    public async Task<(Stream Content, string FileName, string ContentType)> OpenFileAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        var invoice = await LoadReadableAsync(actor, id, ct);
        if (invoice.FileKey is null)
            throw new PortalException("This invoice has no attached file. Use the printable version.", 404);
        var stream = await files.OpenAsync(invoice.FileKey, ct) ?? throw new PortalException("The file is no longer available.", 404);
        return (stream, invoice.FileName ?? "invoice", invoice.FileContentType ?? "application/octet-stream");
    }

    public async Task<string> DtrSummaryCsvAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        var invoice = await LoadReadableAsync(actor, id, ct);
        var snapshot = await db.InvoiceSnapshots.FirstOrDefaultAsync(s => s.InvoiceId == invoice.Id, ct)
                       ?? throw new PortalException("No time-log summary was saved for this invoice.", 404);
        return SnapshotCsv.Render(SnapshotJson.Read(snapshot.Content));
    }

    public async Task<string> PrintableAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        var invoice = await LoadReadableAsync(actor, id, ct);
        var profile = await db.BillingProfiles.FirstOrDefaultAsync(p => p.ClientId == invoice.ClientId, ct);
        var client = await db.Clients.FirstAsync(c => c.Id == invoice.ClientId, ct);
        return InvoiceHtml.Render(invoice, profile, client.Name, "Billing statement");
    }

    // ---- client side ---------------------------------------------------------------------------------------------

    public async Task<InvoicePage> PortalListAsync(Actor actor, int page, int pageSize, CancellationToken ct = default)
    {
        await RequireClientAccessAsync(actor, Permissions.InvoicesView, ct);
        var q = db.Invoices.Where(i => i.ClientId == actor.ClientId && i.ShowInPortal && (i.Status == InvoiceStatus.Approved || i.Status == InvoiceStatus.Issued));
        return await PageAsync(q, page, pageSize, ct);
    }

    public async Task<InvoiceDetailDto> PortalGetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        await RequireClientAccessAsync(actor, Permissions.InvoicesView, ct);
        return await DetailAsync(await LoadVisibleToClientAsync(actor, id, ct), includeDeliveries: false, ct, forClient: true);
    }

    public async Task<ClientBalanceDto> PortalBalanceAsync(Actor actor, CancellationToken ct = default)
    {
        await RequireClientAccessAsync(actor, Permissions.InvoicesView, ct);
        var today = LocalClock.Today(clock);
        var invoices = await db.Invoices.Where(i => i.ClientId == actor.ClientId && i.ShowInPortal && i.Status == InvoiceStatus.Issued).ToListAsync(ct);
        var billed = invoices.Sum(i => i.Total + i.MemoTotal);
        var paid = invoices.Sum(i => i.AmountPaid);
        var overdue = invoices.Where(i => InvoiceMapper.Balance(i) > 0 && i.DueDate < today).Sum(InvoiceMapper.Balance);
        var credit = await PaymentService.CreditAsync(db, actor.ClientId!.Value, ct);
        return new ClientBalanceDto(billed, paid, billed - paid, overdue, credit);
    }

    // ---- helpers -------------------------------------------------------------------------------------------------

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private static void RequireEditable(Invoice invoice)
    {
        if (invoice.Status is not (InvoiceStatus.Draft or InvoiceStatus.ForReview))
            throw new PortalException("An approved invoice is locked. Void it and prepare a corrected one.", 409);
    }

    private async Task<Invoice> LoadAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var invoice = await db.Invoices.Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == id && i.AgencyId == actor.AgencyId, ct)
                      ?? throw new PortalException("Invoice not found.", 404);
        if (!actor.IsAgency && invoice.ClientId != actor.ClientId)
            throw new PortalException("Invoice not found.", 404);
        return invoice;
    }

    /// <summary>Agency staff with billing view, or a client user allowed to download invoices that were made visible to them.</summary>
    private async Task<Invoice> LoadReadableAsync(Actor actor, Guid id, CancellationToken ct)
    {
        if (actor.IsAgency)
        {
            BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
            return await LoadAsync(actor, id, ct);
        }
        await RequireClientAccessAsync(actor, Permissions.InvoicesDownload, ct);
        return await LoadVisibleToClientAsync(actor, id, ct);
    }

    private async Task<Invoice> LoadVisibleToClientAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var invoice = await db.Invoices.Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == id && i.ClientId == actor.ClientId && i.AgencyId == actor.AgencyId, ct);
        if (invoice is null || !invoice.ShowInPortal || invoice.Status is not (InvoiceStatus.Approved or InvoiceStatus.Issued))
            throw new PortalException("Invoice not found.", 404);
        return invoice;
    }

    private async Task RequireClientAccessAsync(Actor actor, string permission, CancellationToken ct)
    {
        if (actor.IsAgency || actor.ClientId is null)
            throw new PortalException("Forbidden.", 403);
        ClientScope.Require(actor, permission);
        var enabled = await db.ModuleSwitches.AnyAsync(m => m.ClientId == actor.ClientId && m.Module == PortalModule.Invoicing && m.Enabled, ct);
        if (!enabled)
            throw new PortalException("Invoices are not enabled for your company.", 403);
    }

    private async Task RecalculateAsync(Invoice invoice, DateTime now, CancellationToken ct)
    {
        if (InvoiceComputation.FromJson(invoice.Computation) is { } computation)
        {
            Reprice(invoice, computation, now);
            return;
        }

        var profile = await db.BillingProfiles.FirstOrDefaultAsync(p => p.ClientId == invoice.ClientId, ct) ?? new ClientBillingProfile();
        var lines = invoice.Lines.Select(l => new BilledLine(l.Kind, l.Description, l.SiteId ?? Guid.Empty, l.ShiftName ?? string.Empty, l.Quantity, l.UnitRate, l.Amount)).ToList();
        var totals = BillingCalculator.Totals(profile, lines);
        invoice.Subtotal = totals.Subtotal;
        invoice.VatAmount = totals.VatAmount;
        invoice.Total = totals.Total;
        invoice.WithholdingExpected = totals.WithholdingExpected;
        invoice.UpdatedAt = now;
    }

    /// <summary>
    /// For a format-priced invoice: prices it again with its manual adjustments as personnel amounts (so the agency fee and taxes follow
    /// the format), then rebuilds the generated lines. Adjustment lines stay as entered, after the generated ones.
    /// </summary>
    private void Reprice(Invoice invoice, InvoiceComputation computation, DateTime now)
    {
        var adjustments = invoice.Lines.Where(l => l.Kind == InvoiceLineKind.Adjustment).OrderBy(l => l.SortOrder).ToList();
        var groups = computation.Input.Groups.Where(g => g.FixedAmount is null)
            .Concat(adjustments.Select(l => new PricingGroupInput($"{InvoiceLineBuilder.AdjustmentPrefix}{l.Id:N}", l.Description, 0, new RateInput(RateBasis.Hourly, 0),
                FixedAmount: l.Amount)))
            .ToList();
        var input = computation.Input with { Groups = groups };
        var result = _engine.Price(input);

        foreach (var generated in invoice.Lines.Where(l => l.Kind != InvoiceLineKind.Adjustment).ToList())
        {
            db.InvoiceLines.Remove(generated);
            invoice.Lines.Remove(generated);
        }

        var order = 0;
        foreach (var line in InvoiceLineBuilder.Build(result, input.Params.Inclusive))
        {
            var row = new InvoiceLine
            {
                AgencyId = invoice.AgencyId, InvoiceId = invoice.Id, SortOrder = order++, Kind = line.Kind, Description = line.Description.Length <= 300 ? line.Description : line.Description[..300],
                GroupKey = line.GroupKey, SiteId = invoice.SiteId, Quantity = line.Quantity, UnitRate = line.UnitRate, Amount = line.Amount, CreatedAt = now, UpdatedAt = now,
            };
            db.InvoiceLines.Add(row);
            // Adding through the DbSet already links it to the tracked invoice's list (relationship fix-up); never add it twice.
            if (!invoice.Lines.Contains(row))
                invoice.Lines.Add(row);
        }
        foreach (var adjustment in adjustments)
        {
            adjustment.SortOrder = order++;
            adjustment.GroupKey = $"{InvoiceLineBuilder.AdjustmentPrefix}{adjustment.Id:N}";
        }

        var (subtotal, vat, total, withholding) = InvoiceLineBuilder.Totals(result);
        invoice.Subtotal = subtotal;
        invoice.VatAmount = vat;
        invoice.Total = total;
        invoice.WithholdingExpected = withholding;
        invoice.Computation = new InvoiceComputation(input, result).ToJson();
        invoice.UpdatedAt = now;
    }

    /// <summary>Saves the time logs behind the invoice as they are now, so later attendance edits never change what the client was shown.</summary>
    private async Task FreezeDtrSummaryAsync(Invoice invoice, DateTime now, CancellationToken ct)
    {
        // A format-priced invoice froze the logs of its own billing lines when it was generated (none, for a fixed billing).
        if (invoice.ArrangementId is not null || await db.InvoiceSnapshots.AnyAsync(s => s.InvoiceId == invoice.Id, ct))
            return;

        var q = db.DtrRecords.Where(r => r.ClientId == invoice.ClientId && r.WorkDate >= invoice.PeriodFrom && r.WorkDate <= invoice.PeriodTo && r.Status != DtrStatus.Pending);
        if (invoice.SiteId is { } siteId) q = q.Where(r => r.SiteId == siteId);
        var records = await q.OrderBy(r => r.WorkDate).ToListAsync(ct);
        if (records.Count == 0)
            return;

        var siteIds = records.Select(r => r.SiteId).Distinct().ToList();
        var guardIds = records.Select(r => r.GuardId).Distinct().ToList();
        var sites = await db.Sites.Where(s => siteIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var guards = await db.Guards.Where(g => guardIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.FullName, ct);
        var rows = records.Select(r => new SnapshotRow(r.WorkDate, sites.GetValueOrDefault(r.SiteId, "—"), guards.GetValueOrDefault(r.GuardId, "—"), r.ShiftName,
            r.TimeIn, r.TimeOut, r.RegularHours, r.OvertimeHours, r.NightDiffHours, r.HolidayHours)).ToList();

        db.InvoiceSnapshots.Add(new InvoiceDtrSnapshot
        {
            AgencyId = invoice.AgencyId, InvoiceId = invoice.Id, RecordCount = rows.Count, Content = SnapshotJson.Write(rows), CreatedAt = now, UpdatedAt = now,
        });
    }

    private async Task<InvoicePage> PageAsync(IQueryable<Invoice> query, int page, int pageSize, CancellationToken ct)
    {
        pageSize = Math.Clamp(pageSize, 1, 200);
        page = Math.Max(1, page);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(i => i.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var clientIds = rows.Select(r => r.ClientId).Distinct().ToList();
        var names = await db.Clients.Where(c => clientIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var today = LocalClock.Today(clock);
        return new InvoicePage(rows.Select(r => InvoiceMapper.ToSummary(r, names.GetValueOrDefault(r.ClientId, "—"), today)).ToList(), total);
    }

    private async Task<InvoiceDetailDto> DetailAsync(Invoice invoice, bool includeDeliveries, CancellationToken ct, bool forClient = false)
    {
        var client = await db.Clients.FirstAsync(c => c.Id == invoice.ClientId, ct);
        var snapshotCount = await db.InvoiceSnapshots.Where(s => s.InvoiceId == invoice.Id).Select(s => s.RecordCount).FirstOrDefaultAsync(ct);
        var deliveries = includeDeliveries && !forClient
            ? (await db.InvoiceDeliveries.Where(d => d.InvoiceId == invoice.Id).OrderByDescending(d => d.At).ToListAsync(ct))
                .Select(d => new DeliveryDto(d.Id, d.ToEmails, d.Succeeded, d.Error, d.At, d.SentBy)).ToList()
            : [];

        var payments = await PaymentService.ForInvoiceAsync(db, invoice.Id, ct);
        var memos = await MemoService.ForInvoiceAsync(db, invoice.Id, ct);
        var lines = invoice.Lines.OrderBy(l => l.SortOrder)
            .Select(l => new InvoiceLineDto(l.Id, l.Kind, l.Description, l.ShiftName, l.Quantity, l.UnitRate, l.Amount, l.Reason, l.GroupKey)).ToList();

        string? arrangementName = null;
        var manualNumber = false;
        if (invoice.ArrangementId is { } arrangementId)
        {
            var arrangement = await db.Arrangements.Where(a => a.Id == arrangementId).Select(a => new { a.Name, a.NumberSeriesId }).FirstOrDefaultAsync(ct);
            arrangementName = arrangement?.Name;
            if (arrangement?.NumberSeriesId is { } seriesId)
                manualNumber = await db.NumberSeries.AnyAsync(s => s.Id == seriesId && s.Mode == NumberingMode.Manual, ct);
        }
        var attachments = await db.InvoiceAttachments.CountAsync(a => a.InvoiceId == invoice.Id && (!forClient || a.VisibleToClient), ct);

        return new InvoiceDetailDto(
            InvoiceMapper.ToSummary(invoice, client.Name, LocalClock.Today(clock)), invoice.Subtotal, invoice.VatAmount, invoice.WithholdingExpected, invoice.Notes,
            invoice.FileName, invoice.VoidReason, invoice.CreatedBy, invoice.SubmittedBy, invoice.SubmittedAt, invoice.ApprovedBy, invoice.ApprovedAt, invoice.IssuedBy,
            invoice.IssuedAt, invoice.VoidedBy, invoice.VoidedAt, snapshotCount, lines, deliveries, payments, memos, invoice.ReferenceNo, invoice.BillingRunId,
            invoice.ArrangementId, arrangementName, manualNumber, attachments);
    }
}

