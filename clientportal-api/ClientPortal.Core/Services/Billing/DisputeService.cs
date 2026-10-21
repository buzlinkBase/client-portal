using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services.Billing;

public interface IDisputeService
{
    Task<IReadOnlyList<DisputeSummaryDto>> ListAsync(Actor actor, Guid? clientId, DisputeStatus? status, CancellationToken ct = default);
    Task<DisputeDetailDto> GetAsync(Actor actor, Guid id, CancellationToken ct = default);
    Task<DisputeDetailDto> CreateAsync(Actor actor, CreateDisputeRequest request, CancellationToken ct = default);
    Task<DisputeDetailDto> CommentAsync(Actor actor, Guid id, string body, CancellationToken ct = default);
    Task<DisputeDetailDto> StartReviewAsync(Actor actor, Guid id, CancellationToken ct = default);
    Task<DisputeDetailDto> ResolveAsync(Actor actor, Guid id, ResolveDisputeRequest request, CancellationToken ct = default);
}

/// <summary>
/// A client flags an invoice, one of its lines or one of its time logs (a guard on a day); the agency answers within the response time,
/// talks it through in a comment thread, then closes it: declined with an explanation, accepted with no change, a credit or debit memo,
/// a correction carried into the next billing cycle, or the invoice voided to be billed again. While a dispute is open its amount is held
/// back from payment reminders.
/// </summary>
public sealed class DisputeService(
    IPortalDb db, IMemoService memos, IActivityRecorder activity, TimeProvider clock, INotificationService? notifications = null,
    Microsoft.Extensions.Options.IOptions<PortalSettings>? options = null) : IDisputeService
{
    private readonly int _responseDays = Math.Max(1, options?.Value.DisputeResponseDays ?? 7);

    // The client hears about what the agency does with their dispute; what the client does is the agency's to see in the HRIS.
    private Task TellClientAsync(Dispute dispute, string title, string? body, CancellationToken ct) =>
        notifications is null
            ? Task.CompletedTask
            : notifications.NotifyClientAsync(dispute.AgencyId, dispute.ClientId, "dispute.updated", title, body, "/disputes", Permissions.DisputesView, dispute.Id, ct);

    public async Task<IReadOnlyList<DisputeSummaryDto>> ListAsync(Actor actor, Guid? clientId, DisputeStatus? status, CancellationToken ct = default)
    {
        var q = db.Disputes.Where(d => d.AgencyId == actor.AgencyId);
        if (actor.IsAgency)
        {
            BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
            if (clientId is { } c) q = q.Where(d => d.ClientId == c);
        }
        else
        {
            await RequireClientAsync(actor, Permissions.DisputesView, ct);
            q = q.Where(d => d.ClientId == actor.ClientId);
        }
        if (status is { } s) q = q.Where(d => d.Status == s);
        return await SummariesAsync(await q.OrderByDescending(d => d.CreatedAt).Take(500).ToListAsync(ct), ct);
    }

    public async Task<DisputeDetailDto> GetAsync(Actor actor, Guid id, CancellationToken ct = default) =>
        await DetailAsync(await LoadReadableAsync(actor, id, ct), ct);

    public async Task<DisputeDetailDto> CreateAsync(Actor actor, CreateDisputeRequest request, CancellationToken ct = default)
    {
        await RequireClientAsync(actor, Permissions.DisputesCreate, ct);
        var invoice = await db.Invoices.Include(i => i.Lines)
                          .FirstOrDefaultAsync(i => i.Id == request.InvoiceId && i.ClientId == actor.ClientId && i.ShowInPortal && i.Status == InvoiceStatus.Issued, ct)
                      ?? throw new PortalException("Invoice not found.", 404);
        var reason = (request.Reason ?? string.Empty).Trim();
        if (reason.Length < 5)
            throw new PortalException("Explain what is wrong, in at least a few words.");
        if (request.Amount <= 0 || request.Amount > invoice.Total)
            throw new PortalException("Enter the amount you are disputing, up to the invoice total.");
        if (request.InvoiceLineId is { } lineId && invoice.Lines.All(l => l.Id != lineId))
            throw new PortalException("That line is not on this invoice.", 404);

        string? timeLog = null;
        if (request.DtrRecordId is { } recordId)
        {
            var record = await db.DtrRecords.FirstOrDefaultAsync(r => r.Id == recordId && r.ClientId == invoice.ClientId
                                                                 && r.WorkDate >= invoice.PeriodFrom && r.WorkDate <= invoice.PeriodTo, ct)
                         ?? throw new PortalException("That time log is not part of this invoice's period.", 404);
            var guard = await db.Guards.Where(g => g.Id == record.GuardId).Select(g => g.FullName).FirstOrDefaultAsync(ct) ?? "Guard";
            timeLog = $"{guard}, {record.WorkDate:MMM d, yyyy}, {record.ShiftName}";
        }

        var now = Now();
        var dispute = new Dispute
        {
            AgencyId = invoice.AgencyId, ClientId = invoice.ClientId, InvoiceId = invoice.Id, InvoiceLineId = request.InvoiceLineId, DtrRecordId = request.DtrRecordId,
            TimeLogLabel = timeLog, DueBy = LocalClock.Today(clock).AddDays(_responseDays), DisputedAmount = BillingCalculator.Money(request.Amount),
            Reason = reason, Status = DisputeStatus.Open, RaisedBy = actor.Name, RaisedByUserId = actor.UserId, CreatedAt = now, UpdatedAt = now,
        };
        db.Disputes.Add(dispute);
        activity.Record(invoice.AgencyId, invoice.ClientId, actor.UserId, "dispute.raised", "dispute", $"{invoice.Number} {request.Amount:N2}: {reason}", entityId: invoice.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(dispute, ct);
    }

    public async Task<DisputeDetailDto> CommentAsync(Actor actor, Guid id, string body, CancellationToken ct = default)
    {
        var dispute = await LoadReadableAsync(actor, id, ct);
        if (actor.IsAgency)
            BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        else
            ClientScope.Require(actor, Permissions.DisputesCreate);
        body = (body ?? string.Empty).Trim();
        if (body.Length == 0 || body.Length > 2000)
            throw new PortalException("Write a comment of up to 2000 characters.");
        if (dispute.Status is DisputeStatus.Resolved or DisputeStatus.Declined)
            throw new PortalException("This dispute is closed. Raise a new one if something is still wrong.", 409);

        var now = Now();
        db.DisputeComments.Add(new DisputeComment
        {
            AgencyId = dispute.AgencyId, DisputeId = dispute.Id, Author = actor.Name, FromAgency = actor.IsAgency, Body = body, At = now, CreatedAt = now, UpdatedAt = now,
        });
        await db.SaveChangesAsync(ct);
        if (actor.IsAgency)
            await TellClientAsync(dispute, "The agency replied to your dispute", body.Length <= 200 ? body : body[..200], ct);
        return await DetailAsync(dispute, ct);
    }

    public async Task<DisputeDetailDto> StartReviewAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var dispute = await LoadReadableAsync(actor, id, ct);
        if (dispute.Status != DisputeStatus.Open)
            throw new PortalException("Only an open dispute can be put under review.", 409);

        dispute.Status = DisputeStatus.UnderReview;
        dispute.UpdatedAt = Now();
        await db.SaveChangesAsync(ct);
        await TellClientAsync(dispute, "Your dispute is under review", null, ct);
        return await DetailAsync(dispute, ct);
    }

    public async Task<DisputeDetailDto> ResolveAsync(Actor actor, Guid id, ResolveDisputeRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var dispute = await LoadReadableAsync(actor, id, ct);
        if (dispute.Status is DisputeStatus.Resolved or DisputeStatus.Declined)
            throw new PortalException("This dispute is already closed.", 409);
        var resolution = request.Resolution
                         ?? (!request.Accept ? DisputeResolution.Declined : request.CreditSubtotal is > 0 ? DisputeResolution.CreditMemo : DisputeResolution.NoChange);
        var amount = request.Amount ?? request.CreditSubtotal ?? 0;
        var declined = resolution == DisputeResolution.Declined;
        var outcome = (request.Outcome ?? string.Empty).Trim();
        if (outcome.Length < 3)
            throw new PortalException(declined ? "Explain to the client why the dispute is declined." : "Describe what was done.");

        var invoice = await db.Invoices.FirstAsync(i => i.Id == dispute.InvoiceId, ct);
        var now = Now();
        switch (resolution)
        {
            case DisputeResolution.CreditMemo or DisputeResolution.DebitMemo:
                // A memo is an approval-level action: it changes what the client owes now.
                BillingGuard.RequireAgency(actor, AgencyPermissions.BillingApprove);
                if (amount <= 0)
                    throw new PortalException("Enter the memo amount.");
                var kind = resolution == DisputeResolution.CreditMemo ? MemoKind.Credit : MemoKind.Debit;
                for (var attempt = 1; ; attempt++)
                {
                    try
                    {
                        var memo = await memos.AddForDisputeAsync(actor, invoice, kind, amount, $"Dispute: {dispute.Reason}", dispute.Id, ct);
                        dispute.MemoId = memo.Id;
                        ApplyOutcome(dispute, DisputeStatus.Resolved, resolution, outcome, actor, now);
                        await db.SaveChangesAsync(ct);
                        break;
                    }
                    catch (DbUpdateException) when (attempt < 4)
                    {
                        db.ResetTracking();
                        dispute = await db.Disputes.FirstAsync(d => d.Id == id, ct);
                        invoice = await db.Invoices.FirstAsync(i => i.Id == dispute.InvoiceId, ct);
                    }
                }
                break;

            case DisputeResolution.NextCycleAdjustment:
                var subject = dispute.TimeLogLabel ?? dispute.Reason;
                var description = $"{(amount < 0 ? "Credit" : "Charge")} for dispute on invoice {invoice.Number}: {subject}";
                var adjustment = await BillingAdjustmentService.AddAsync(db, dispute.AgencyId, dispute.ClientId, request.ArrangementId ?? invoice.ArrangementId, amount,
                    description.Length <= 300 ? description : description[..300], outcome, dispute.Id, invoice.Id, actor.Name, now, ct);
                dispute.AdjustmentId = adjustment.Id;
                ApplyOutcome(dispute, DisputeStatus.Resolved, resolution, outcome, actor, now);
                await db.SaveChangesAsync(ct);
                break;

            case DisputeResolution.VoidAndRebill:
                BillingGuard.RequireAgency(actor, AgencyPermissions.BillingApprove);
                await InvoiceVoiding.VoidAsync(db, invoice, $"Dispute: {outcome}", actor.Name, now, ct);
                activity.Record(invoice.AgencyId, invoice.ClientId, actor.UserId, "invoice.voided", "invoice", $"{invoice.Number}: dispute {outcome}", entityId: invoice.Id, actorName: actor.Name);
                ApplyOutcome(dispute, DisputeStatus.Resolved, resolution, outcome, actor, now);
                await db.SaveChangesAsync(ct);
                break;

            default:
                ApplyOutcome(dispute, declined ? DisputeStatus.Declined : DisputeStatus.Resolved, resolution, outcome, actor, now);
                await db.SaveChangesAsync(ct);
                break;
        }

        activity.Record(dispute.AgencyId, dispute.ClientId, actor.UserId, declined ? "dispute.declined" : "dispute.resolved", "dispute", $"{resolution}: {outcome}",
            entityId: dispute.InvoiceId, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        await TellClientAsync(dispute, declined ? "Your dispute was declined" : "Your dispute was resolved", outcome.Length <= 200 ? outcome : outcome[..200], ct);
        return await DetailAsync(dispute, ct);
    }

    /// <summary>Total amount currently disputed per invoice (open or under review): held back from reminders.</summary>
    public static async Task<Dictionary<Guid, decimal>> OpenAmountsAsync(IPortalDb db, IReadOnlyCollection<Guid> invoiceIds, CancellationToken ct) =>
        (await db.Disputes.Where(d => invoiceIds.Contains(d.InvoiceId) && (d.Status == DisputeStatus.Open || d.Status == DisputeStatus.UnderReview)).ToListAsync(ct))
        .GroupBy(d => d.InvoiceId).ToDictionary(g => g.Key, g => g.Sum(d => d.DisputedAmount));

    // ---- helpers -------------------------------------------------------------------------------------------------

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private void ApplyOutcome(Dispute dispute, DisputeStatus status, DisputeResolution resolution, string outcome, Actor actor, DateTime now)
    {
        dispute.Status = status;
        dispute.Resolution = resolution;
        dispute.Outcome = outcome;
        dispute.ResolvedBy = actor.Name;
        dispute.ResolvedAt = now;
        dispute.UpdatedAt = now;
        db.DisputeComments.Add(new DisputeComment
        {
            AgencyId = dispute.AgencyId, DisputeId = dispute.Id, Author = actor.Name, FromAgency = true,
            Body = (status == DisputeStatus.Declined ? "Declined: " : "Resolved: ") + outcome, At = now, CreatedAt = now, UpdatedAt = now,
        });
    }

    private async Task RequireClientAsync(Actor actor, string permission, CancellationToken ct)
    {
        if (actor.IsAgency || actor.ClientId is null)
            throw new PortalException("Forbidden.", 403);
        ClientScope.Require(actor, permission);
        if (!await db.ModuleSwitches.AnyAsync(m => m.ClientId == actor.ClientId && m.Module == PortalModule.Disputes && m.Enabled, ct))
            throw new PortalException("Billing disputes are not enabled for your company.", 403);
    }

    private async Task<Dispute> LoadReadableAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var dispute = await db.Disputes.FirstOrDefaultAsync(d => d.Id == id && d.AgencyId == actor.AgencyId, ct) ?? throw new PortalException("Dispute not found.", 404);
        if (actor.IsAgency)
            BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        else
        {
            await RequireClientAsync(actor, Permissions.DisputesView, ct);
            if (dispute.ClientId != actor.ClientId)
                throw new PortalException("Dispute not found.", 404);
        }
        return dispute;
    }

    private async Task<IReadOnlyList<DisputeSummaryDto>> SummariesAsync(List<Dispute> disputes, CancellationToken ct)
    {
        var invoiceIds = disputes.Select(d => d.InvoiceId).Distinct().ToList();
        var clientIds = disputes.Select(d => d.ClientId).Distinct().ToList();
        var numbers = await db.Invoices.Where(i => invoiceIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Number ?? "—", ct);
        var names = await db.Clients.Where(c => clientIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var today = LocalClock.Today(clock);
        return disputes.Select(d =>
        {
            var open = d.Status is DisputeStatus.Open or DisputeStatus.UnderReview;
            // Disputes raised before response times existed have no due date.
            DateOnly? dueBy = d.DueBy == default ? null : d.DueBy;
            var raised = DateOnly.FromDateTime(d.CreatedAt);
            var ended = open ? today : DateOnly.FromDateTime(d.ResolvedAt ?? d.UpdatedAt);
            return new DisputeSummaryDto(d.Id, d.InvoiceId, numbers.GetValueOrDefault(d.InvoiceId, "—"), d.ClientId, names.GetValueOrDefault(d.ClientId, "—"),
                d.Status, d.DisputedAmount, d.Reason, d.RaisedBy, d.CreatedAt, d.ResolvedAt, d.Outcome, dueBy, open && dueBy is { } due && today > due,
                Math.Max(0, ended.DayNumber - raised.DayNumber), d.Resolution, d.TimeLogLabel);
        }).ToList();
    }

    private async Task<DisputeDetailDto> DetailAsync(Dispute dispute, CancellationToken ct)
    {
        var summary = (await SummariesAsync([dispute], ct))[0];
        var line = dispute.InvoiceLineId is { } lineId ? await db.InvoiceLines.Where(l => l.Id == lineId).Select(l => l.Description).FirstOrDefaultAsync(ct) : null;
        var comments = await db.DisputeComments.Where(c => c.DisputeId == dispute.Id).OrderBy(c => c.At).ToListAsync(ct);
        return new DisputeDetailDto(summary, line, dispute.ResolvedBy, dispute.MemoId,
            comments.Select(c => new DisputeCommentDto(c.Id, c.Author, c.FromAgency, c.Body, c.At)).ToList(), dispute.AdjustmentId);
    }
}
