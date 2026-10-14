using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Core.Services.Dtr;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClientPortal.Core.Services.Billing;

public interface IPaymentService
{
    // Agency side
    Task<IReadOnlyList<PaymentDto>> ListAsync(Actor actor, Guid? clientId, PaymentRecordStatus? status, CancellationToken ct = default);
    Task<PaymentDto> RecordAsync(Actor actor, RecordPaymentRequest request, CancellationToken ct = default);
    Task<PaymentDto> ConfirmAsync(Actor actor, Guid id, ConfirmPaymentRequest request, CancellationToken ct = default);
    Task<PaymentDto> RejectAsync(Actor actor, Guid id, string reason, CancellationToken ct = default);
    Task<PaymentDto> AllocateAsync(Actor actor, Guid id, AllocatePaymentRequest request, CancellationToken ct = default);
    Task<PaymentDto> SetCheckStatusAsync(Actor actor, Guid id, CheckStatus status, CancellationToken ct = default);
    Task<(Stream Content, string FileName, string ContentType)> OpenProofAsync(Actor actor, Guid id, CancellationToken ct = default);

    // Client side
    Task<IReadOnlyList<PaymentSummaryDto>> PortalListAsync(Actor actor, CancellationToken ct = default);
    Task<PaymentSummaryDto> SubmitProofAsync(Actor actor, SubmitProofRequest request, UploadedFile proof, CancellationToken ct = default);
}

/// <summary>
/// Payments are recorded against invoices through allocations, so one payment can settle several invoices, a part payment leaves a
/// balance, and an overpayment stays as a credit that can be applied to the next invoice. An invoice's paid amount and payment status
/// are always recomputed from the allocations, never edited by hand.
/// </summary>
public sealed class PaymentService(
    IPortalDb db,
    IFileStore files,
    IActivityRecorder activity,
    IOptions<PortalSettings> options,
    TimeProvider clock) : IPaymentService
{
    private readonly PortalSettings _s = options.Value;

    /// <summary>A payment counts toward invoices once it is confirmed and, for a check, neither post-dated nor bounced.</summary>
    public static bool Counts(Payment p) => p.Status == PaymentRecordStatus.Confirmed && p.CheckStatus is CheckStatus.None or CheckStatus.Cleared;

    public async Task<IReadOnlyList<PaymentDto>> ListAsync(Actor actor, Guid? clientId, PaymentRecordStatus? status, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        var q = db.Payments.Where(p => p.AgencyId == actor.AgencyId);
        if (clientId is { } id) q = q.Where(p => p.ClientId == id);
        if (status is { } s) q = q.Where(p => p.Status == s);
        var payments = await q.OrderByDescending(p => p.PaymentDate).ThenByDescending(p => p.CreatedAt).Take(500).ToListAsync(ct);
        return await MapAsync(payments, ct);
    }

    public async Task<PaymentDto> RecordAsync(Actor actor, RecordPaymentRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var client = await ClientScope.ResolveAsync(db, actor, request.ClientId, ct);
        if (request.Amount <= 0)
            throw new PortalException("The payment amount must be more than zero.");
        if (string.IsNullOrWhiteSpace(request.Reference) && request.Method != PaymentMethod.Cash)
            throw new PortalException("Enter the payment reference.");

        var today = LocalClock.Today(clock);
        var checkStatus = CheckStatus.None;
        if (request.Method == PaymentMethod.Check)
        {
            if (string.IsNullOrWhiteSpace(request.CheckNumber) || request.CheckDate is null)
                throw new PortalException("Enter the check number and the check date.");
            checkStatus = request.CheckDate > today ? CheckStatus.PostDated : CheckStatus.Cleared;
        }

        var now = Now();
        var payment = new Payment
        {
            AgencyId = client.AgencyId, ClientId = client.Id, PaymentDate = request.PaymentDate, Amount = request.Amount, Method = request.Method,
            Reference = (request.Reference ?? string.Empty).Trim(), Status = PaymentRecordStatus.Confirmed, SubmittedBy = actor.Name,
            CheckNumber = request.CheckNumber?.Trim(), CheckBank = request.CheckBank?.Trim(), CheckDate = request.CheckDate, CheckStatus = checkStatus,
            ReceiptNumber = request.ReceiptNumber?.Trim(), Notes = request.Notes?.Trim(), ReviewedBy = actor.Name, ReviewedAt = now, CreatedAt = now, UpdatedAt = now,
        };
        db.Payments.Add(payment);
        await AddAllocationsAsync(payment, request.Allocations ?? [], now, ct);

        activity.Record(client.AgencyId, client.Id, actor.UserId, "payment.recorded", "payment", $"{request.Amount:N2} {request.Method} {payment.Reference}", entityId: payment.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        await RecalculateInvoicesAsync(payment.Id, ct);
        return (await MapAsync([payment], ct))[0];
    }

    public async Task<PaymentDto> ConfirmAsync(Actor actor, Guid id, ConfirmPaymentRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var payment = await LoadAsync(actor, id, ct);
        if (payment.Status != PaymentRecordStatus.Pending)
            throw new PortalException("Only a payment waiting for review can be confirmed.", 409);

        var now = Now();
        var allocations = request.Allocations;
        if (allocations is null && payment.ClaimedInvoiceId is { } claimed)
        {
            // Default to what the client said the payment was for, up to what that invoice still owes.
            var invoice = await db.Invoices.FirstOrDefaultAsync(i => i.Id == claimed && i.ClientId == payment.ClientId, ct);
            if (invoice is { Status: InvoiceStatus.Issued })
            {
                var owed = await OwedAsync(invoice, ct);
                if (owed > 0)
                    allocations = [new AllocationRequest(invoice.Id, Math.Min(owed, payment.Amount))];
            }
        }

        payment.Status = PaymentRecordStatus.Confirmed;
        payment.ReviewedBy = actor.Name;
        payment.ReviewedAt = now;
        payment.ReceiptNumber = request.ReceiptNumber?.Trim() ?? payment.ReceiptNumber;
        payment.UpdatedAt = now;
        await AddAllocationsAsync(payment, allocations ?? [], now, ct);

        activity.Record(payment.AgencyId, payment.ClientId, actor.UserId, "payment.confirmed", "payment", $"{payment.Amount:N2} {payment.Reference}", entityId: payment.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        await RecalculateInvoicesAsync(payment.Id, ct);
        return (await MapAsync([payment], ct))[0];
    }

    public async Task<PaymentDto> RejectAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var payment = await LoadAsync(actor, id, ct);
        reason = (reason ?? string.Empty).Trim();
        if (reason.Length < 3)
            throw new PortalException("Give the client a reason for rejecting the proof.");
        if (payment.Status != PaymentRecordStatus.Pending)
            throw new PortalException("Only a payment waiting for review can be rejected.", 409);

        var now = Now();
        payment.Status = PaymentRecordStatus.Rejected;
        payment.RejectReason = reason;
        payment.ReviewedBy = actor.Name;
        payment.ReviewedAt = now;
        payment.UpdatedAt = now;
        activity.Record(payment.AgencyId, payment.ClientId, actor.UserId, "payment.rejected", "payment", $"{payment.Amount:N2}: {reason}", entityId: payment.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return (await MapAsync([payment], ct))[0];
    }

    public async Task<PaymentDto> AllocateAsync(Actor actor, Guid id, AllocatePaymentRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var payment = await LoadAsync(actor, id, ct);
        if (payment.Status != PaymentRecordStatus.Confirmed)
            throw new PortalException("Only a confirmed payment can be applied to invoices.", 409);
        if (request.Allocations.Count == 0)
            throw new PortalException("Choose at least one invoice.");

        await AddAllocationsAsync(payment, request.Allocations, Now(), ct);
        activity.Record(payment.AgencyId, payment.ClientId, actor.UserId, "payment.allocated", "payment", $"{payment.Amount:N2} to {request.Allocations.Count} invoice(s)", entityId: payment.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        await RecalculateInvoicesAsync(payment.Id, ct);
        return (await MapAsync([payment], ct))[0];
    }

    public async Task<PaymentDto> SetCheckStatusAsync(Actor actor, Guid id, CheckStatus status, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var payment = await LoadAsync(actor, id, ct);
        if (payment.Method != PaymentMethod.Check)
            throw new PortalException("Only a check payment has a clearing status.", 409);
        if (status == CheckStatus.None)
            throw new PortalException("Choose cleared, bounced or post-dated.");

        payment.CheckStatus = status;
        payment.UpdatedAt = Now();
        activity.Record(payment.AgencyId, payment.ClientId, actor.UserId, "payment.check-status", "payment", $"{payment.CheckNumber}: {status}", entityId: payment.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        // A bounced or post-dated check stops counting, and a cleared one starts counting, on every invoice it was applied to.
        await RecalculateInvoicesAsync(payment.Id, ct);
        return (await MapAsync([payment], ct))[0];
    }

    public async Task<(Stream Content, string FileName, string ContentType)> OpenProofAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        Payment payment;
        if (actor.IsAgency)
        {
            BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
            payment = await LoadAsync(actor, id, ct);
        }
        else
        {
            await RequireClientAccessAsync(actor, Permissions.PaymentsView, ct);
            payment = await db.Payments.FirstOrDefaultAsync(p => p.Id == id && p.ClientId == actor.ClientId && p.AgencyId == actor.AgencyId, ct)
                      ?? throw new PortalException("Payment not found.", 404);
        }
        if (payment.ProofKey is null)
            throw new PortalException("This payment has no proof attached.", 404);
        var stream = await files.OpenAsync(payment.ProofKey, ct) ?? throw new PortalException("The file is no longer available.", 404);
        return (stream, payment.ProofFileName ?? "proof", payment.ProofContentType ?? "application/octet-stream");
    }

    public async Task<IReadOnlyList<PaymentSummaryDto>> PortalListAsync(Actor actor, CancellationToken ct = default)
    {
        await RequireClientAccessAsync(actor, Permissions.PaymentsView, ct);
        var payments = await db.Payments.Where(p => p.ClientId == actor.ClientId).OrderByDescending(p => p.PaymentDate).ThenByDescending(p => p.CreatedAt).Take(500).ToListAsync(ct);
        return (await MapAsync(payments, ct)).Select(p => p.Summary).ToList();
    }

    public async Task<PaymentSummaryDto> SubmitProofAsync(Actor actor, SubmitProofRequest request, UploadedFile proof, CancellationToken ct = default)
    {
        await RequireClientAccessAsync(actor, Permissions.PaymentsSubmitProof, ct);
        if (request.Amount <= 0)
            throw new PortalException("Enter the amount you paid.");
        if (request.PaymentDate > LocalClock.Today(clock).AddDays(1))
            throw new PortalException("The payment date cannot be in the future.");

        if (request.InvoiceId is { } invoiceId
            && !await db.Invoices.AnyAsync(i => i.Id == invoiceId && i.ClientId == actor.ClientId && i.ShowInPortal && i.Status == InvoiceStatus.Issued, ct))
            throw new PortalException("Invoice not found.", 404);

        var checkedFile = FileGuard.Validate(proof.Content, _s.MaxUploadBytes);
        var key = FileGuard.NewKey(actor.AgencyId, actor.ClientId!.Value, "proofs", checkedFile.Extension);
        await files.SaveAsync(key, new MemoryStream(proof.Content), checkedFile.ContentType, ct);

        var now = Now();
        var payment = new Payment
        {
            AgencyId = actor.AgencyId, ClientId = actor.ClientId.Value, PaymentDate = request.PaymentDate, Amount = request.Amount, Method = request.Method,
            Reference = (request.Reference ?? string.Empty).Trim(), Status = PaymentRecordStatus.Pending, SubmittedByClient = true, SubmittedBy = actor.Name,
            ClaimedInvoiceId = request.InvoiceId, ProofKey = key, ProofFileName = FileGuard.DisplayName(proof.FileName, "proof" + checkedFile.Extension),
            ProofContentType = checkedFile.ContentType, Notes = request.Notes?.Trim(), CreatedAt = now, UpdatedAt = now,
        };
        db.Payments.Add(payment);
        activity.Record(actor.AgencyId, actor.ClientId.Value, actor.UserId, "payment.proof-submitted", "payment", $"{request.Amount:N2} {request.Reference}", entityId: payment.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return InvoiceMapper.ToSummary(payment, 0);
    }

    // ---- shared with the invoice service ------------------------------------------------------------------------

    /// <summary>The client's unused credit: confirmed, counted payments minus what has been applied to invoices.</summary>
    public static async Task<decimal> CreditAsync(IPortalDb db, Guid clientId, CancellationToken ct)
    {
        var payments = await db.Payments.Where(p => p.ClientId == clientId && p.Status == PaymentRecordStatus.Confirmed).ToListAsync(ct);
        var counted = payments.Where(Counts).ToList();
        var ids = counted.Select(p => p.Id).ToList();
        var allocated = await db.PaymentAllocations.Where(a => ids.Contains(a.PaymentId)).SumAsync(a => (decimal?)a.Amount, ct) ?? 0;
        return Math.Max(0, counted.Sum(p => p.Amount) - allocated);
    }

    public static async Task<IReadOnlyList<PaymentSummaryDto>> ForInvoiceAsync(IPortalDb db, Guid invoiceId, CancellationToken ct)
    {
        var allocations = await db.PaymentAllocations.Where(a => a.InvoiceId == invoiceId).ToListAsync(ct);
        var ids = allocations.Select(a => a.PaymentId).Distinct().ToList();
        var payments = await db.Payments.Where(p => ids.Contains(p.Id)).OrderBy(p => p.PaymentDate).ToListAsync(ct);
        return payments.Select(p => InvoiceMapper.ToSummary(p, allocations.Where(a => a.PaymentId == p.Id).Sum(a => a.Amount))).ToList();
    }

    // ---- helpers -------------------------------------------------------------------------------------------------

    /// <summary>
    /// What an invoice can still take: its total minus everything already applied from confirmed payments, including a post-dated check
    /// that has not cleared yet (it is not counted as paid, but its money is spoken for). A bounced check frees its share again.
    /// </summary>
    private async Task<decimal> OwedAsync(Invoice invoice, CancellationToken ct)
    {
        var applied = await (from a in db.PaymentAllocations
                             join p in db.Payments on a.PaymentId equals p.Id
                             where a.InvoiceId == invoice.Id && p.Status == PaymentRecordStatus.Confirmed && p.CheckStatus != CheckStatus.Bounced
                             select (decimal?)a.Amount).SumAsync(ct) ?? 0;
        return invoice.Total + invoice.MemoTotal - applied;
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private async Task<Payment> LoadAsync(Actor actor, Guid id, CancellationToken ct) =>
        await db.Payments.FirstOrDefaultAsync(p => p.Id == id && p.AgencyId == actor.AgencyId, ct) ?? throw new PortalException("Payment not found.", 404);

    private async Task RequireClientAccessAsync(Actor actor, string permission, CancellationToken ct)
    {
        if (actor.IsAgency || actor.ClientId is null)
            throw new PortalException("Forbidden.", 403);
        ClientScope.Require(actor, permission);
        var enabled = await db.ModuleSwitches.AnyAsync(m => m.ClientId == actor.ClientId && m.Module == PortalModule.Payments && m.Enabled, ct);
        if (!enabled)
            throw new PortalException("Payments are not enabled for your company.", 403);
    }

    /// <summary>
    /// Applies amounts of one payment to invoices of the same client. Each invoice must be issued and not void, no allocation may
    /// exceed what the invoice still owes, and a payment can never be applied for more than it is worth.
    /// </summary>
    private async Task AddAllocationsAsync(Payment payment, IReadOnlyList<AllocationRequest> requested, DateTime now, CancellationToken ct)
    {
        if (requested.Count == 0)
            return;
        if (requested.Any(a => a.Amount <= 0))
            throw new PortalException("Each amount applied to an invoice must be more than zero.");
        if (requested.GroupBy(a => a.InvoiceId).Any(g => g.Count() > 1))
            throw new PortalException("An invoice appears twice in the allocation.");

        var existing = await db.PaymentAllocations.Where(a => a.PaymentId == payment.Id).SumAsync(a => (decimal?)a.Amount, ct) ?? 0;
        if (existing + requested.Sum(a => a.Amount) > payment.Amount)
            throw new PortalException("The amounts applied are more than the payment.");

        var ids = requested.Select(a => a.InvoiceId).ToList();
        var invoices = await db.Invoices.Where(i => ids.Contains(i.Id) && i.ClientId == payment.ClientId).ToDictionaryAsync(i => i.Id, ct);
        foreach (var allocation in requested)
        {
            if (!invoices.TryGetValue(allocation.InvoiceId, out var invoice))
                throw new PortalException("Invoice not found for this client.", 404);
            if (invoice.Status != InvoiceStatus.Issued)
                throw new PortalException($"Invoice {invoice.Number} is not issued, so it cannot receive a payment.", 409);
            var owed = await OwedAsync(invoice, ct);
            if (allocation.Amount > owed)
                throw new PortalException($"Invoice {invoice.Number} only owes {owed:N2}.", 409);

            db.PaymentAllocations.Add(new PaymentAllocation
            {
                AgencyId = payment.AgencyId, PaymentId = payment.Id, InvoiceId = invoice.Id, Amount = allocation.Amount, CreatedAt = now, UpdatedAt = now,
            });
            // Kept current inside this save so two allocations in one request cannot both use up the same balance.
            if (Counts(payment))
                invoice.AmountPaid += allocation.Amount;
        }
    }

    /// <summary>Recomputes paid amount and payment status of every invoice a payment touches, from the allocations of counted payments.</summary>
    private async Task RecalculateInvoicesAsync(Guid paymentId, CancellationToken ct)
    {
        var invoiceIds = await db.PaymentAllocations.Where(a => a.PaymentId == paymentId).Select(a => a.InvoiceId).Distinct().ToListAsync(ct);
        if (invoiceIds.Count == 0)
            return;

        var invoices = await db.Invoices.Where(i => invoiceIds.Contains(i.Id)).ToListAsync(ct);
        var allocations = await db.PaymentAllocations.Where(a => invoiceIds.Contains(a.InvoiceId)).ToListAsync(ct);
        var paymentIds = allocations.Select(a => a.PaymentId).Distinct().ToList();
        var counted = (await db.Payments.Where(p => paymentIds.Contains(p.Id)).ToListAsync(ct)).Where(Counts).Select(p => p.Id).ToHashSet();

        var now = Now();
        foreach (var invoice in invoices)
        {
            invoice.AmountPaid = allocations.Where(a => a.InvoiceId == invoice.Id && counted.Contains(a.PaymentId)).Sum(a => a.Amount);
            invoice.PaymentStatus = InvoiceMapper.PaymentStatusFor(invoice);
            invoice.UpdatedAt = now;
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task<IReadOnlyList<PaymentDto>> MapAsync(IReadOnlyList<Payment> payments, CancellationToken ct)
    {
        var ids = payments.Select(p => p.Id).ToList();
        var clientIds = payments.Select(p => p.ClientId).Distinct().ToList();
        var allocated = await db.PaymentAllocations.Where(a => ids.Contains(a.PaymentId)).GroupBy(a => a.PaymentId)
            .Select(g => new { g.Key, Total = g.Sum(a => a.Amount) }).ToDictionaryAsync(x => x.Key, x => x.Total, ct);
        var names = await db.Clients.Where(c => clientIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        return payments.Select(p => new PaymentDto(InvoiceMapper.ToSummary(p, allocated.GetValueOrDefault(p.Id)), p.ClientId, names.GetValueOrDefault(p.ClientId, "—"),
            p.CheckNumber, p.CheckBank, p.CheckDate, p.Notes, p.SubmittedBy, p.ReviewedBy)).ToList();
    }
}


