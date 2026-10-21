using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services.Billing;

public interface IBillingAdjustmentService
{
    Task<IReadOnlyList<BillingAdjustmentDto>> ListAsync(Actor actor, Guid clientId, AdjustmentStatus? status, CancellationToken ct = default);
    Task<BillingAdjustmentDto> CreateAsync(Actor actor, CreateBillingAdjustmentRequest request, CancellationToken ct = default);
    Task<BillingAdjustmentDto> CancelAsync(Actor actor, Guid id, CancellationToken ct = default);
}

/// <summary>
/// Corrections carried into a client's next billing cycle: late DTR corrections, resolved disputes, missed or double-billed hours. The next
/// billing run adds each pending one to its arrangement's invoice (see BillingRunService); only a pending one can be cancelled.
/// </summary>
public sealed class BillingAdjustmentService(IPortalDb db, IActivityRecorder activity, TimeProvider clock) : IBillingAdjustmentService
{
    public const decimal MaxAmount = 100_000_000m;

    public async Task<IReadOnlyList<BillingAdjustmentDto>> ListAsync(Actor actor, Guid clientId, AdjustmentStatus? status, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        var q = db.BillingAdjustments.Where(a => a.ClientId == client.Id);
        if (status is { } s)
            q = q.Where(a => a.Status == s);
        return await MapAsync(await q.OrderByDescending(a => a.CreatedAt).Take(500).ToListAsync(ct), ct);
    }

    public async Task<BillingAdjustmentDto> CreateAsync(Actor actor, CreateBillingAdjustmentRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var client = await ClientScope.ResolveAsync(db, actor, request.ClientId, ct);
        var adjustment = await AddAsync(db, client.AgencyId, client.Id, request.ArrangementId, request.Amount, request.Description, request.Reason, null, null, actor.Name,
            clock.GetUtcNow().UtcDateTime, ct);
        activity.Record(client.AgencyId, client.Id, actor.UserId, "billing.adjustment-added", "adjustment", $"{adjustment.Amount:N2}: {adjustment.Description}",
            entityId: adjustment.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return (await MapAsync([adjustment], ct))[0];
    }

    public async Task<BillingAdjustmentDto> CancelAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var adjustment = await db.BillingAdjustments.FirstOrDefaultAsync(a => a.Id == id && a.AgencyId == actor.AgencyId, ct)
                         ?? throw new PortalException("Adjustment not found.", 404);
        if (adjustment.Status != AdjustmentStatus.Pending)
            throw new PortalException("Only an adjustment still waiting for the next billing can be cancelled. Remove it from its invoice instead.", 409);

        adjustment.Status = AdjustmentStatus.Cancelled;
        adjustment.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        activity.Record(adjustment.AgencyId, adjustment.ClientId, actor.UserId, "billing.adjustment-cancelled", "adjustment", adjustment.Description,
            entityId: adjustment.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return (await MapAsync([adjustment], ct))[0];
    }

    /// <summary>Validates and queues an adjustment on the current unit of work (also used by dispute resolution); the caller saves.</summary>
    public static async Task<BillingAdjustment> AddAsync(
        IPortalDb db, Guid agencyId, Guid clientId, Guid? arrangementId, decimal amount, string? description, string? reason, Guid? disputeId, Guid? sourceInvoiceId,
        string createdBy, DateTime now, CancellationToken ct)
    {
        amount = BillingCalculator.Money(amount);
        if (amount == 0 || Math.Abs(amount) > MaxAmount)
            throw new PortalException("Enter the amount: positive to bill the client, negative to credit them.");
        var text = (description ?? string.Empty).Trim();
        var why = (reason ?? string.Empty).Trim();
        if (text.Length is 0 or > 300)
            throw new PortalException("Describe the adjustment as it should read on the invoice (up to 300 characters).");
        if (why.Length < 3)
            throw new PortalException("Give a reason for the adjustment.");
        if (arrangementId is { } a && !await db.Arrangements.AnyAsync(x => x.Id == a && x.ClientId == clientId, ct))
            throw new PortalException("Arrangement not found.", 404);

        var adjustment = new BillingAdjustment
        {
            AgencyId = agencyId, ClientId = clientId, ArrangementId = arrangementId, Amount = amount, Description = text, Reason = why[..Math.Min(why.Length, 1000)],
            DisputeId = disputeId, SourceInvoiceId = sourceInvoiceId, Status = AdjustmentStatus.Pending, CreatedBy = createdBy, CreatedAt = now, UpdatedAt = now,
        };
        db.BillingAdjustments.Add(adjustment);
        return adjustment;
    }

    private async Task<List<BillingAdjustmentDto>> MapAsync(IReadOnlyList<BillingAdjustment> rows, CancellationToken ct)
    {
        var arrangementIds = rows.Where(r => r.ArrangementId != null).Select(r => r.ArrangementId!.Value).Distinct().ToList();
        var names = await db.Arrangements.Where(a => arrangementIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var invoiceIds = rows.Where(r => r.AppliedInvoiceId != null).Select(r => r.AppliedInvoiceId!.Value).Distinct().ToList();
        var numbers = await db.Invoices.Where(i => invoiceIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Number ?? "(draft)", ct);
        return rows.Select(r => new BillingAdjustmentDto(r.Id, r.ClientId, r.ArrangementId, r.ArrangementId is { } a ? names.GetValueOrDefault(a) : null, r.Amount,
            r.Description, r.Reason, r.DisputeId, r.SourceInvoiceId, r.Status, r.AppliedInvoiceId, r.AppliedInvoiceId is { } i ? numbers.GetValueOrDefault(i) : null,
            r.AppliedAt, r.CreatedBy, r.CreatedAt)).ToList();
    }
}
