using ClientPortal.Core.Abstractions;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services.Billing;

/// <summary>
/// Voiding an invoice, shared by the invoice workflow and dispute resolution (void and re-bill). The number stays on record as void; any
/// next-cycle adjustments the invoice carried wait for the next billing run again. The caller checks permissions and saves.
/// </summary>
public static class InvoiceVoiding
{
    public static async Task VoidAsync(IPortalDb db, Invoice invoice, string reason, string actorName, DateTime now, CancellationToken ct)
    {
        if (invoice.Status == InvoiceStatus.Voided)
            throw new PortalException("The invoice is already void.", 409);
        if (invoice.AmountPaid > 0)
            throw new PortalException("Payments are applied to this invoice. Move them to another invoice first.", 409);

        invoice.Status = InvoiceStatus.Voided;
        invoice.VoidReason = reason;
        invoice.VoidedBy = actorName;
        invoice.VoidedAt = now;
        invoice.UpdatedAt = now;
        await ReleaseAdjustmentsAsync(db, invoice.Id, null, now, ct);
    }

    /// <summary>Puts adjustments billed on an invoice (or the one billed by a given line) back in the queue for the next billing run.</summary>
    public static async Task ReleaseAdjustmentsAsync(IPortalDb db, Guid invoiceId, Guid? lineId, DateTime now, CancellationToken ct)
    {
        var q = db.BillingAdjustments.Where(a => a.AppliedInvoiceId == invoiceId && a.Status == AdjustmentStatus.Applied);
        if (lineId is { } id)
            q = q.Where(a => a.AppliedLineId == id);
        foreach (var adjustment in await q.ToListAsync(ct))
        {
            adjustment.Status = AdjustmentStatus.Pending;
            adjustment.AppliedInvoiceId = null;
            adjustment.AppliedLineId = null;
            adjustment.AppliedAt = null;
            adjustment.UpdatedAt = now;
        }
    }
}
