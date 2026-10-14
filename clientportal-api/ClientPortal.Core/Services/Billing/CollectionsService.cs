using System.Net;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClientPortal.Core.Services.Billing;

public interface ICollectionsService
{
    Task<CollectionNoteDto> AddNoteAsync(Actor actor, Guid invoiceId, CollectionNoteRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<CollectionNoteDto>> NotesAsync(Actor actor, Guid invoiceId, CancellationToken ct = default);
    Task<IReadOnlyList<OverdueRow>> OverdueAsync(Actor actor, Guid? clientId, CancellationToken ct = default);
    Task<AgingReport> AgingAsync(Actor actor, Guid? clientId, DateOnly? asOf, CancellationToken ct = default);
    Task<DashboardDto> DashboardAsync(Actor actor, Guid? clientId, DateOnly? from, DateOnly? to, CancellationToken ct = default);
    Task<CollectionsReport> CollectionsReportAsync(Actor actor, Guid? clientId, DateOnly from, DateOnly to, PaymentMethod? method, CancellationToken ct = default);
    Task<IReadOnlyList<BillingSummaryRow>> BillingSummaryAsync(Actor actor, DateOnly from, DateOnly to, CancellationToken ct = default);
    Task<IReadOnlyList<Missing2307Row>> Missing2307Async(Actor actor, Guid? clientId, CancellationToken ct = default);

    /// <summary>Sends the due reminders for every agency. Run daily by a background worker; safe to run more than once a day.</summary>
    Task<int> RunRemindersAsync(CancellationToken ct = default);
}

/// <summary>Everything about getting paid: follow-up notes, the overdue list, automatic reminders, and the aging, collections and summary reports.</summary>
public sealed class CollectionsService(IPortalDb db, IEmailSender email, IOptions<PortalSettings> options, IActivityRecorder activity, TimeProvider clock) : ICollectionsService
{
    private readonly PortalSettings _s = options.Value;

    // ---- notes ---------------------------------------------------------------------------------------------------

    public async Task<CollectionNoteDto> AddNoteAsync(Actor actor, Guid invoiceId, CollectionNoteRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var invoice = await db.Invoices.FirstOrDefaultAsync(i => i.Id == invoiceId && i.AgencyId == actor.AgencyId, ct) ?? throw new PortalException("Invoice not found.", 404);
        var note = (request.Note ?? string.Empty).Trim();
        var contact = (request.Contact ?? string.Empty).Trim();
        if (note.Length == 0 || contact.Length == 0)
            throw new PortalException("Write who you contacted and what was said.");

        var now = clock.GetUtcNow().UtcDateTime;
        var row = new CollectionNote
        {
            AgencyId = invoice.AgencyId, ClientId = invoice.ClientId, InvoiceId = invoice.Id, Kind = request.Kind, Contact = contact[..Math.Min(contact.Length, 200)],
            Note = note[..Math.Min(note.Length, 1000)], PromisedDate = request.PromisedDate, At = now, By = actor.Name, CreatedAt = now, UpdatedAt = now,
        };
        db.CollectionNotes.Add(row);
        activity.Record(invoice.AgencyId, invoice.ClientId, actor.UserId, "collections.note", "invoice", $"{request.Kind} {contact}", entityId: invoice.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return Map(row);
    }

    public async Task<IReadOnlyList<CollectionNoteDto>> NotesAsync(Actor actor, Guid invoiceId, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        return (await db.CollectionNotes.Where(n => n.InvoiceId == invoiceId && n.AgencyId == actor.AgencyId).OrderByDescending(n => n.At).ToListAsync(ct)).Select(Map).ToList();
    }

    // ---- lists and reports ---------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<OverdueRow>> OverdueAsync(Actor actor, Guid? clientId, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        var today = LocalClock.Today(clock);
        var invoices = (await UnpaidAsync(actor.AgencyId, clientId, ct)).Where(i => i.DueDate < today).ToList();
        var ids = invoices.Select(i => i.Id).ToList();
        var disputed = await DisputeService.OpenAmountsAsync(db, ids, ct);
        var notes = (await db.CollectionNotes.Where(n => ids.Contains(n.InvoiceId)).ToListAsync(ct)).GroupBy(n => n.InvoiceId).ToDictionary(g => g.Key, g => g.OrderByDescending(n => n.At).First());
        var names = await ClientNamesAsync(invoices.Select(i => i.ClientId), ct);

        // Most urgent first: the longest overdue, then the biggest amount.
        return invoices.Select(i => new OverdueRow(i.Id, i.Number ?? "—", i.ClientId, names.GetValueOrDefault(i.ClientId, "—"), i.DueDate, today.DayNumber - i.DueDate.DayNumber,
                InvoiceMapper.Balance(i), disputed.GetValueOrDefault(i.Id), notes.GetValueOrDefault(i.Id)?.At, notes.GetValueOrDefault(i.Id)?.PromisedDate))
            .OrderByDescending(r => r.DaysOverdue).ThenByDescending(r => r.Balance).ToList();
    }

    public async Task<AgingReport> AgingAsync(Actor actor, Guid? clientId, DateOnly? asOf, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        var date = asOf ?? LocalClock.Today(clock);
        var invoices = await UnpaidAsync(actor.AgencyId, clientId, ct);
        var names = await ClientNamesAsync(invoices.Select(i => i.ClientId), ct);

        var rows = invoices.GroupBy(i => i.ClientId).Select(g =>
        {
            var buckets = new decimal[5];
            foreach (var invoice in g.Where(i => i.InvoiceDate <= date))
                buckets[Bucket(date.DayNumber - invoice.DueDate.DayNumber)] += InvoiceMapper.Balance(invoice);
            return new AgingRow(g.Key, names.GetValueOrDefault(g.Key, "—"), buckets[0], buckets[1], buckets[2], buckets[3], buckets[4], buckets.Sum());
        }).OrderByDescending(r => r.Total).ToList();

        var totals = new AgingRow(Guid.Empty, "Total", rows.Sum(r => r.Current), rows.Sum(r => r.Days1To30), rows.Sum(r => r.Days31To60), rows.Sum(r => r.Days61To90), rows.Sum(r => r.Over90), rows.Sum(r => r.Total));
        return new AgingReport(date, rows, totals);
    }

    /// <summary>0 = not yet due, 1 = 1-30 days late, 2 = 31-60, 3 = 61-90, 4 = over 90.</summary>
    public static int Bucket(int daysPastDue) => daysPastDue switch { <= 0 => 0, <= 30 => 1, <= 60 => 2, <= 90 => 3, _ => 4 };

    public async Task<DashboardDto> DashboardAsync(Actor actor, Guid? clientId, DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        var today = LocalClock.Today(clock);
        var start = from ?? new DateOnly(today.Year, today.Month, 1);
        var end = to ?? start.AddMonths(1).AddDays(-1);

        var scope = db.Invoices.Where(i => i.AgencyId == actor.AgencyId);
        if (clientId is { } c) scope = scope.Where(i => i.ClientId == c);

        var issued = await scope.Where(i => i.Status == InvoiceStatus.Issued).ToListAsync(ct);
        var billed = issued.Where(i => i.InvoiceDate >= start && i.InvoiceDate <= end).Sum(i => i.Total + i.MemoTotal);
        var unpaid = issued.Where(i => InvoiceMapper.Balance(i) > 0).ToList();

        var payments = db.Payments.Where(p => p.AgencyId == actor.AgencyId && p.PaymentDate >= start && p.PaymentDate <= end && p.Status == PaymentRecordStatus.Confirmed);
        if (clientId is { } pc) payments = payments.Where(p => p.ClientId == pc);
        var collected = (await payments.ToListAsync(ct)).Where(PaymentService.Counts).Sum(p => p.Amount);

        var pending = db.Payments.Where(p => p.AgencyId == actor.AgencyId && p.Status == PaymentRecordStatus.Pending);
        var disputes = db.Disputes.Where(d => d.AgencyId == actor.AgencyId && (d.Status == DisputeStatus.Open || d.Status == DisputeStatus.UnderReview));
        if (clientId is { } dc)
        {
            pending = pending.Where(p => p.ClientId == dc);
            disputes = disputes.Where(d => d.ClientId == dc);
        }

        return new DashboardDto(start, end, billed, collected, unpaid.Sum(InvoiceMapper.Balance), unpaid.Where(i => i.DueDate < today).Sum(InvoiceMapper.Balance),
            await scope.CountAsync(i => i.Status == InvoiceStatus.Draft, ct), await scope.CountAsync(i => i.Status == InvoiceStatus.ForReview, ct),
            await pending.CountAsync(ct), await disputes.CountAsync(ct), unpaid.Count(i => i.DueDate < today));
    }

    public async Task<CollectionsReport> CollectionsReportAsync(Actor actor, Guid? clientId, DateOnly from, DateOnly to, PaymentMethod? method, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        if (to < from)
            throw new PortalException("The end date is before the start date.");
        var q = db.Payments.Where(p => p.AgencyId == actor.AgencyId && p.PaymentDate >= from && p.PaymentDate <= to && p.Status == PaymentRecordStatus.Confirmed);
        if (clientId is { } c) q = q.Where(p => p.ClientId == c);
        if (method is { } m) q = q.Where(p => p.Method == m);
        var payments = (await q.OrderBy(p => p.PaymentDate).ToListAsync(ct)).Where(PaymentService.Counts).ToList();
        var names = await ClientNamesAsync(payments.Select(p => p.ClientId), ct);

        var rows = payments.Select(p => new CollectionRow(p.Id, p.PaymentDate, p.ClientId, names.GetValueOrDefault(p.ClientId, "—"), p.Method, p.Reference, p.Amount)).ToList();
        var byMethod = rows.GroupBy(r => r.Method).Select(g => new MethodTotal(g.Key, g.Sum(r => r.Amount), g.Count())).OrderByDescending(x => x.Total).ToList();
        return new CollectionsReport(from, to, rows, byMethod, rows.Sum(r => r.Amount));
    }

    public async Task<IReadOnlyList<BillingSummaryRow>> BillingSummaryAsync(Actor actor, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        var invoices = await db.Invoices.Where(i => i.AgencyId == actor.AgencyId && i.Status == InvoiceStatus.Issued && i.InvoiceDate >= from && i.InvoiceDate <= to).ToListAsync(ct);
        var payments = (await db.Payments.Where(p => p.AgencyId == actor.AgencyId && p.PaymentDate >= from && p.PaymentDate <= to && p.Status == PaymentRecordStatus.Confirmed).ToListAsync(ct))
            .Where(PaymentService.Counts).ToList();
        var names = await ClientNamesAsync(invoices.Select(i => i.ClientId).Concat(payments.Select(p => p.ClientId)), ct);

        string Month(DateOnly d) => $"{d.Year}-{d.Month:D2}";
        var keys = invoices.Select(i => (i.ClientId, Month: Month(i.InvoiceDate))).Concat(payments.Select(p => (p.ClientId, Month: Month(p.PaymentDate)))).Distinct();
        return keys.Select(k => new BillingSummaryRow(k.ClientId, names.GetValueOrDefault(k.ClientId, "—"), k.Month,
                invoices.Where(i => i.ClientId == k.ClientId && Month(i.InvoiceDate) == k.Month).Sum(i => i.Total + i.MemoTotal),
                payments.Where(p => p.ClientId == k.ClientId && Month(p.PaymentDate) == k.Month).Sum(p => p.Amount)))
            .OrderBy(r => r.Month).ThenBy(r => r.ClientName).ToList();
    }

    /// <summary>Invoices that expect tax to be withheld but have no 2307 for the full amount yet.</summary>
    public async Task<IReadOnlyList<Missing2307Row>> Missing2307Async(Actor actor, Guid? clientId, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        var q = db.Invoices.Where(i => i.AgencyId == actor.AgencyId && i.Status == InvoiceStatus.Issued && i.WithholdingExpected > 0 && i.PaymentStatus == PaymentStatus.Paid);
        if (clientId is { } c) q = q.Where(i => i.ClientId == c);
        var invoices = await q.ToListAsync(ct);
        var ids = invoices.Select(i => i.Id).ToList();
        var received = (await db.Withholding2307s.Where(w => ids.Contains(w.InvoiceId)).ToListAsync(ct)).GroupBy(w => w.InvoiceId).ToDictionary(g => g.Key, g => g.Sum(w => w.AmountWithheld));
        var names = await ClientNamesAsync(invoices.Select(i => i.ClientId), ct);

        return invoices.Where(i => received.GetValueOrDefault(i.Id) < i.WithholdingExpected)
            .Select(i => new Missing2307Row(i.Id, i.Number ?? "—", i.ClientId, names.GetValueOrDefault(i.ClientId, "—"), i.InvoiceDate, i.WithholdingExpected, received.GetValueOrDefault(i.Id)))
            .OrderBy(r => r.InvoiceDate).ToList();
    }

    // ---- reminders -----------------------------------------------------------------------------------------------

    public async Task<int> RunRemindersAsync(CancellationToken ct = default)
    {
        var today = LocalClock.Today(clock);
        var offsets = _s.ReminderOffsets.Distinct().OrderBy(o => o).ToList();
        if (offsets.Count == 0)
            return 0;

        // Only emailed invoices are chased by the system; a "billing record only" invoice is the agency's own to follow up.
        var invoices = await db.Invoices.Where(i => i.Status == InvoiceStatus.Issued && i.Delivery == DeliveryMode.Email).ToListAsync(ct);
        invoices = invoices.Where(i => InvoiceMapper.Balance(i) > 0).ToList();
        var ids = invoices.Select(i => i.Id).ToList();
        var already = (await db.ReminderLogs.Where(r => ids.Contains(r.InvoiceId)).ToListAsync(ct)).Select(r => (r.InvoiceId, r.OffsetDays)).ToHashSet();
        var disputed = await DisputeService.OpenAmountsAsync(db, ids, ct);
        var clientIds = invoices.Select(i => i.ClientId).Distinct().ToList();
        var profiles = await db.BillingProfiles.Where(p => clientIds.Contains(p.ClientId)).ToDictionaryAsync(p => p.ClientId, ct);
        var names = await ClientNamesAsync(clientIds, ct);

        var sent = 0;
        foreach (var invoice in invoices)
        {
            var daysFromDue = today.DayNumber - invoice.DueDate.DayNumber;
            // Only the latest reminder step reached counts, so a server that was down never sends a pile of old reminders at once.
            var due = offsets.Where(o => o <= daysFromDue).Cast<int?>().LastOrDefault();
            if (due is not { } offset || already.Contains((invoice.Id, offset)))
                continue;

            var owed = InvoiceMapper.Balance(invoice) - disputed.GetValueOrDefault(invoice.Id);
            if (owed <= 0)
                continue;
            var recipients = BillingProfileService.SplitEmails(profiles.GetValueOrDefault(invoice.ClientId)?.BillingEmails);
            if (recipients.Count == 0)
                continue;

            var now = clock.GetUtcNow().UtcDateTime;
            try
            {
                var body = ReminderBody(invoice, names.GetValueOrDefault(invoice.ClientId, "your company"), offset, owed, disputed.GetValueOrDefault(invoice.Id));
                foreach (var to in recipients)
                    await email.SendAsync(to, ReminderSubject(invoice, offset), body, ct);
                db.ReminderLogs.Add(new ReminderLog { AgencyId = invoice.AgencyId, InvoiceId = invoice.Id, OffsetDays = offset, SentAt = now, Succeeded = true, CreatedAt = now, UpdatedAt = now });
                activity.Record(invoice.AgencyId, invoice.ClientId, null, "collections.reminder", "invoice", $"{invoice.Number}: reminder ({offset:+#;-#;0} days from due date)", entityId: invoice.Id, actorName: "System");
                sent++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Not logged as sent, so the next run tries again.
                _ = ex;
            }
        }

        await db.SaveChangesAsync(ct);
        return sent;
    }

    private string ReminderSubject(Invoice invoice, int offset) => offset < 0
        ? $"Payment reminder: invoice {invoice.Number} is due on {invoice.DueDate:yyyy-MM-dd}"
        : offset == 0 ? $"Invoice {invoice.Number} is due today" : $"Overdue: invoice {invoice.Number} is {offset} day(s) past due";

    private string ReminderBody(Invoice invoice, string clientName, int offset, decimal owed, decimal disputed)
    {
        var link = $"{_s.PortalBaseUrl.TrimEnd('/')}/invoices/{invoice.Id}";
        var when = offset < 0 ? $"is due on {invoice.DueDate:yyyy-MM-dd}" : offset == 0 ? "is due today" : $"was due on {invoice.DueDate:yyyy-MM-dd} and is now {offset} day(s) overdue";
        var note = disputed > 0 ? $"<p>The {disputed:N2} you disputed is not included while it is under review.</p>" : string.Empty;
        return $"<p>Hello,</p><p>This is a reminder that invoice <b>{WebUtility.HtmlEncode(invoice.Number)}</b> for {WebUtility.HtmlEncode(clientName)} {when}.</p>"
               + $"<p>Amount to pay: <b>PHP {owed:N2}</b></p>{note}<p>Already paid? Upload your proof of payment in the portal so we can confirm it.</p>"
               + $"<p><a href=\"{link}\">View the invoice</a></p>";
    }

    // ---- helpers -------------------------------------------------------------------------------------------------

    private async Task<List<Invoice>> UnpaidAsync(Guid agencyId, Guid? clientId, CancellationToken ct)
    {
        var q = db.Invoices.Where(i => i.AgencyId == agencyId && i.Status == InvoiceStatus.Issued);
        if (clientId is { } c) q = q.Where(i => i.ClientId == c);
        return (await q.ToListAsync(ct)).Where(i => InvoiceMapper.Balance(i) > 0).ToList();
    }

    private async Task<Dictionary<Guid, string>> ClientNamesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return await db.Clients.Where(c => list.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
    }

    private static CollectionNoteDto Map(CollectionNote n) => new(n.Id, n.InvoiceId, n.Kind, n.Contact, n.Note, n.PromisedDate, n.At, n.By);
}
