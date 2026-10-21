using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Services.Billing.Formats;
using ClientPortal.Core.Services.Billing.Pricing;
using ClientPortal.Core.Services.Dtr;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services.Billing;

public interface IMemoService
{
    Task<IReadOnlyList<MemoDto>> ListAsync(Actor actor, Guid? clientId, Guid? invoiceId, CancellationToken ct = default);
    Task<MemoDto> CreateAsync(Actor actor, CreateMemoRequest request, CancellationToken ct = default);

    /// <summary>Used by dispute resolution, which has already checked the caller. Adds to the current unit of work; the caller saves.</summary>
    Task<Memo> AddForDisputeAsync(Actor actor, Invoice invoice, MemoKind kind, decimal amount, string reason, Guid disputeId, CancellationToken ct = default);
}

/// <summary>
/// Credit and debit memos change what a client owes on an issued invoice without touching the locked invoice itself. They are numbered from their
/// own strict sequences (CM and DM) and are never edited or deleted. On an invoice priced with a billing format the amount entered is the
/// personnel amount: the agency fee and VAT on it follow the invoice's own format (VAT on the fee only, for most security billings).
/// </summary>
public sealed class MemoService(IPortalDb db, IActivityRecorder activity, TimeProvider clock, IBillingEngine? engine = null) : IMemoService
{
    private readonly IBillingEngine _engine = engine ?? BillingEngine.Default;

    public async Task<IReadOnlyList<MemoDto>> ListAsync(Actor actor, Guid? clientId, Guid? invoiceId, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        var q = db.Memos.Where(m => m.AgencyId == actor.AgencyId);
        if (clientId is { } c) q = q.Where(m => m.ClientId == c);
        if (invoiceId is { } i) q = q.Where(m => m.InvoiceId == i);
        return (await q.OrderByDescending(m => m.MemoDate).ThenByDescending(m => m.CreatedAt).Take(500).ToListAsync(ct)).Select(Map).ToList();
    }

    public async Task<MemoDto> CreateAsync(Actor actor, CreateMemoRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingApprove);
        var invoice = await db.Invoices.FirstOrDefaultAsync(i => i.Id == request.InvoiceId && i.AgencyId == actor.AgencyId, ct) ?? throw new PortalException("Invoice not found.", 404);
        var reason = (request.Reason ?? string.Empty).Trim();
        if (reason.Length < 3)
            throw new PortalException("Give a reason for the memo.");

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var memo = await AddAsync(actor, invoice, request.Kind, request.Subtotal, reason, null, ct);
                await db.SaveChangesAsync(ct);
                return Map(memo);
            }
            catch (DbUpdateException) when (attempt < 4)
            {
                // Two memos took the same number at once; start again from what is really stored.
                db.ResetTracking();
                invoice = await db.Invoices.FirstAsync(i => i.Id == request.InvoiceId, ct);
            }
        }
    }

    public async Task<Memo> AddForDisputeAsync(Actor actor, Invoice invoice, MemoKind kind, decimal amount, string reason, Guid disputeId, CancellationToken ct = default) =>
        await AddAsync(actor, invoice, kind, amount, reason, disputeId, ct);

    public static async Task<IReadOnlyList<MemoDto>> ForInvoiceAsync(IPortalDb db, Guid invoiceId, CancellationToken ct) =>
        (await db.Memos.Where(m => m.InvoiceId == invoiceId).OrderBy(m => m.MemoDate).ThenBy(m => m.CreatedAt).ToListAsync(ct)).Select(Map).ToList();

    private async Task<Memo> AddAsync(Actor actor, Invoice invoice, MemoKind kind, decimal subtotal, string reason, Guid? disputeId, CancellationToken ct)
    {
        if (invoice.Status != InvoiceStatus.Issued)
            throw new PortalException("A memo can only be raised against an issued invoice.", 409);
        if (subtotal <= 0)
            throw new PortalException("The memo amount must be more than zero.");

        decimal vat;
        decimal total;
        if (InvoiceComputation.FromJson(invoice.Computation) is { } computation)
        {
            // The amount is for personnel; the fee and taxes follow the invoice's own format.
            var priced = _engine.Price(computation.Input with
            {
                Groups = [new PricingGroupInput("memo", "Memo", 0, new RateInput(RateBasis.Hourly, 0), FixedAmount: subtotal)],
            });
            subtotal = priced.Gross - priced.Vat;
            vat = priced.Vat;
            total = priced.Gross;
        }
        else
        {
            var profile = await db.BillingProfiles.FirstOrDefaultAsync(p => p.ClientId == invoice.ClientId, ct);
            vat = BillingCalculator.Money(subtotal * (profile?.VatRate ?? 0));
            total = BillingCalculator.Money(subtotal) + vat;
        }
        if (kind == MemoKind.Credit && total > InvoiceMapper.Balance(invoice))
            throw new PortalException($"A credit cannot be more than what the client still owes ({InvoiceMapper.Balance(invoice):N2}).", 409);

        var now = clock.GetUtcNow().UtcDateTime;
        var today = LocalClock.Today(clock);
        var prefix = kind == MemoKind.Credit ? "CM" : "DM";
        var memo = new Memo
        {
            AgencyId = invoice.AgencyId, ClientId = invoice.ClientId, InvoiceId = invoice.Id, Kind = kind,
            Number = await InvoiceNumbering.NextAsync(db, invoice.AgencyId, prefix, today.Year, now, ct), MemoDate = today,
            Subtotal = BillingCalculator.Money(subtotal), VatAmount = vat, Total = total, Reason = reason, DisputeId = disputeId, CreatedBy = actor.Name,
            CreatedAt = now, UpdatedAt = now,
        };
        db.Memos.Add(memo);

        invoice.MemoTotal += kind == MemoKind.Credit ? -total : total;
        invoice.PaymentStatus = InvoiceMapper.PaymentStatusFor(invoice);
        invoice.UpdatedAt = now;
        activity.Record(invoice.AgencyId, invoice.ClientId, actor.UserId, kind == MemoKind.Credit ? "memo.credit" : "memo.debit", "memo", $"{memo.Number} {total:N2}: {reason}", entityId: invoice.Id, actorName: actor.Name);
        return memo;
    }

    internal static MemoDto Map(Memo m) => new(m.Id, m.InvoiceId, m.Kind, m.Number, m.MemoDate, m.Subtotal, m.VatAmount, m.Total, m.Reason, m.CreatedBy);
}

