using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Services.Billing.Documents;
using ClientPortal.Core.Services.Billing.Pricing;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services.Billing.Formats;

public interface IBillingRunService
{
    Task<BillingRunPreviewDto> PreviewAsync(Actor actor, BillingRunRequest request, CancellationToken ct = default);
    Task<BillingRunDto> GenerateAsync(Actor actor, BillingRunRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<BillingRunDto>> ListAsync(Actor actor, Guid clientId, CancellationToken ct = default);
    Task<BillingRunDto> GetAsync(Actor actor, Guid id, CancellationToken ct = default);
}

/// <summary>
/// A billing cycle of a client: prices every active arrangement (or the ones picked) for the period from verified time logs and makes
/// one draft invoice per arrangement, all under one reference number. Preview runs the same checks and pricing without saving anything.
/// </summary>
public sealed class BillingRunService(IPortalDb db, IBillingEngine engine, IActivityRecorder activity, TimeProvider clock) : IBillingRunService
{
    public const int MaxPeriodDays = 93;

    public async Task<BillingRunPreviewDto> PreviewAsync(Actor actor, BillingRunRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        return (await PlanAsync(actor, request, ct)).Preview;
    }

    public async Task<BillingRunDto> GenerateAsync(Actor actor, BillingRunRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var plan = await PlanAsync(actor, request, ct);
        if (!plan.Preview.CanGenerate)
        {
            var blocking = plan.Preview.Issues.Concat(plan.Preview.Arrangements.SelectMany(a => a.Issues)).Where(i => i.Blocking).Select(i => i.Message).Distinct().ToList();
            throw new PortalException(blocking.Count > 0 ? string.Join(" ", blocking.Take(5)) : "Nothing to bill in this period.", 409);
        }

        var now = Now();
        var today = LocalClock.Today(clock);
        var reference = await ReferenceAsync(actor, request, now, today, ct);
        var profile = plan.Profile!;
        var run = new BillingRun
        {
            AgencyId = plan.Client.AgencyId, ClientId = plan.Client.Id, PeriodFrom = request.From, PeriodTo = request.To, ReferenceNo = reference,
            Notes = Clean(request.Notes, 1000), CreatedBy = actor.Name, CreatedByUserId = actor.UserId, CreatedAt = now, UpdatedAt = now,
        };
        db.BillingRuns.Add(run);
        var attendance = await AttendanceSnapshotAsync(plan.Items, ct);

        // An invoice voided for this same period and arrangement (void and re-bill) is replaced by the new one.
        var arrangementIds = plan.Items.Select(i => i.Arrangement.Id).ToList();
        var replaced = (await db.Invoices
                .Where(i => i.ArrangementId != null && arrangementIds.Contains(i.ArrangementId.Value) && i.Status == InvoiceStatus.Voided
                            && i.PeriodFrom == request.From && i.PeriodTo == request.To)
                .OrderByDescending(i => i.VoidedAt).Select(i => new { i.ArrangementId, i.Id }).ToListAsync(ct))
            .GroupBy(i => i.ArrangementId!.Value).ToDictionary(g => g.Key, g => g.First().Id);

        foreach (var item in plan.Items)
        {
            var (subtotal, vat, total, withholding) = InvoiceLineBuilder.Totals(item.Result!);
            var invoice = new Invoice
            {
                AgencyId = run.AgencyId, ClientId = run.ClientId, Source = InvoiceSource.Generated, Status = InvoiceStatus.Draft, Delivery = profile.DefaultDelivery,
                ShowInPortal = profile.ShowInPortalByDefault, PeriodFrom = request.From, PeriodTo = request.To, SiteId = item.Arrangement.SiteId, InvoiceDate = today,
                DueDate = today.AddDays(profile.PaymentTermsDays), Subtotal = subtotal, VatAmount = vat, Total = total, WithholdingExpected = withholding,
                Notes = run.Notes, CreatedBy = actor.Name, CreatedByUserId = actor.UserId, BillingRunId = run.Id, ArrangementId = item.Arrangement.Id,
                ReferenceNo = reference, FormatVersion = item.Format.Version, FormatSnapshot = FormatDocument.Write(Snapshot(item)),
                Computation = new InvoiceComputation(item.Pricing.Request, item.Result!).ToJson(),
                SupersedesInvoiceId = replaced.TryGetValue(item.Arrangement.Id, out var old) ? old : null, CreatedAt = now, UpdatedAt = now,
            };
            db.Invoices.Add(invoice);
            var order = 0;
            foreach (var line in InvoiceLineBuilder.Build(item.Result!, item.Format.Inclusive))
            {
                db.InvoiceLines.Add(new InvoiceLine
                {
                    AgencyId = run.AgencyId, InvoiceId = invoice.Id, SortOrder = order++, Kind = line.Kind, Description = Clean(line.Description, 300)!, GroupKey = line.GroupKey,
                    SiteId = item.Arrangement.SiteId, Quantity = line.Quantity, UnitRate = line.UnitRate, Amount = line.Amount, CreatedAt = now, UpdatedAt = now,
                });
            }

            // Carried-over adjustments become adjustment lines; removing such a line (or voiding the invoice) puts the adjustment back in the queue.
            foreach (var (adjustment, lineId) in item.Adjustments)
            {
                db.InvoiceLines.Add(new InvoiceLine
                {
                    Id = lineId, AgencyId = run.AgencyId, InvoiceId = invoice.Id, SortOrder = order++, Kind = InvoiceLineKind.Adjustment,
                    Description = adjustment.Description, GroupKey = $"{InvoiceLineBuilder.AdjustmentPrefix}{lineId:N}", Quantity = 1, UnitRate = adjustment.Amount,
                    Amount = adjustment.Amount, Reason = Clean($"Carried over: {adjustment.Reason}", 500), CreatedAt = now, UpdatedAt = now,
                });
                adjustment.Status = AdjustmentStatus.Applied;
                adjustment.AppliedInvoiceId = invoice.Id;
                adjustment.AppliedLineId = lineId;
                adjustment.AppliedAt = now;
                adjustment.UpdatedAt = now;
            }
            // The time logs behind each billing line, frozen now: the packet's attachments are built from them, never from later edits.
            var frozen = item.Pricing.RowsByGroup
                .SelectMany(kv => kv.Value.Where(r => attendance.ContainsKey(r.Id)).Select(r => attendance[r.Id] with { GroupKey = kv.Key }))
                .OrderBy(r => r.Date).ThenBy(r => r.Guard).ToList();
            if (frozen.Count > 0)
                db.InvoiceSnapshots.Add(new InvoiceDtrSnapshot
                {
                    AgencyId = run.AgencyId, InvoiceId = invoice.Id, RecordCount = frozen.Count, Content = FormatDocument.Write(frozen), CreatedAt = now, UpdatedAt = now,
                });

            activity.Record(run.AgencyId, run.ClientId, actor.UserId, "invoice.generated", "invoice",
                $"{item.Arrangement.Name} ref {reference} {request.From:yyyy-MM-dd}..{request.To:yyyy-MM-dd} total {total:N2}", entityId: invoice.Id, actorName: actor.Name);
        }

        activity.Record(run.AgencyId, run.ClientId, actor.UserId, "billing.run-generated", "billing-run", $"ref {reference}: {plan.Items.Count} invoice(s)", entityId: run.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return await GetAsync(actor, run.Id, ct);
    }

    public async Task<IReadOnlyList<BillingRunDto>> ListAsync(Actor actor, Guid clientId, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        var runs = await db.BillingRuns.Where(r => r.ClientId == client.Id).OrderByDescending(r => r.PeriodFrom).ThenByDescending(r => r.CreatedAt).Take(100).ToListAsync(ct);
        return await MapAsync(runs, client.Name, ct);
    }

    public async Task<BillingRunDto> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        var run = await db.BillingRuns.FirstOrDefaultAsync(r => r.Id == id && r.AgencyId == actor.AgencyId, ct) ?? throw new PortalException("Billing run not found.", 404);
        var client = await db.Clients.FirstAsync(c => c.Id == run.ClientId, ct);
        return (await MapAsync([run], client.Name, ct))[0];
    }

    // ---- planning ------------------------------------------------------------------------------------------------

    private sealed record PlanItem(
        BillingArrangement Arrangement, BillingFormat Format, ArrangementPricing Pricing, PricedResult? Result, IReadOnlyList<CarriedAdjustment> Adjustments);

    /// <summary>A pending adjustment and the id its invoice line will take (the pricing key is built from it, as for manual adjustment lines).</summary>
    private sealed record CarriedAdjustment(BillingAdjustment Adjustment, Guid LineId);

    private sealed record Plan(Client Client, ClientBillingProfile? Profile, IReadOnlyList<PlanItem> Items, BillingRunPreviewDto Preview);

    private async Task<Plan> PlanAsync(Actor actor, BillingRunRequest request, CancellationToken ct)
    {
        var client = await ClientScope.ResolveAsync(db, actor, request.ClientId, ct);
        if (request.To < request.From)
            throw new PortalException("The end date is before the start date.");
        if (request.To.DayNumber - request.From.DayNumber + 1 > MaxPeriodDays)
            throw new PortalException($"Choose a billing period of at most {MaxPeriodDays} days.");

        var issues = new List<BillingIssue>();
        var profile = await db.BillingProfiles.FirstOrDefaultAsync(p => p.ClientId == client.Id, ct);
        if (profile is null)
            issues.Add(new BillingIssue("no-profile", "Set up this client's billing profile (registered name, terms, delivery) first.", true));

        var picked = request.ArrangementIds?.ToHashSet();
        var arrangements = await db.Arrangements.Include(a => a.Groups).ThenInclude(g => g.Rates)
            .Where(a => a.ClientId == client.Id && a.IsActive).OrderBy(a => a.SortOrder).ThenBy(a => a.Name).ToListAsync(ct);
        if (picked is { Count: > 0 })
            arrangements = arrangements.Where(a => picked.Contains(a.Id)).ToList();
        if (arrangements.Count == 0)
            issues.Add(new BillingIssue("no-arrangements", "This client has no active billing arrangement. Add one under billing setup.", true));

        var formatIds = arrangements.Select(a => a.BillingFormatId).Distinct().ToList();
        var formats = await db.BillingFormats.Where(f => formatIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, ct);

        var records = await db.DtrRecords.Where(r => r.ClientId == client.Id && r.WorkDate >= request.From && r.WorkDate <= request.To).ToListAsync(ct);
        var needsAttendance = arrangements.Any(a => formats.TryGetValue(a.BillingFormatId, out var f) && f.Method != PricingMethod.Fixed);
        if (needsAttendance)
        {
            var unverified = records.Count(r => r.Status == DtrStatus.Pending);
            if (unverified > 0)
                issues.Add(new BillingIssue("pending-logs", $"{unverified} time log(s) in this period are not verified yet. Verify the period first.", true));
            var unsigned = records.Count(r => r.Status != DtrStatus.SignedOff);
            if (profile?.RequireClientSignOff == true && unsigned > 0)
                issues.Add(new BillingIssue("unsigned-logs", $"{unsigned} time log(s) are waiting for the client's sign-off.", true));
        }

        var rows = records.Where(r => r.Status != DtrStatus.Pending)
            .Select(r => new AttendanceRow(r.Id, r.SiteId, r.PostId, r.GuardId, r.WorkDate, r.ShiftName, r.RegularHours, r.OvertimeHours, r.OvertimeApproved,
                r.NightDiffHours, r.HolidayHours))
            .ToList();

        var arrangementIds = arrangements.Select(a => a.Id).ToList();
        var overlapping = await db.Invoices
            .Where(i => i.ArrangementId != null && arrangementIds.Contains(i.ArrangementId.Value) && i.Status != InvoiceStatus.Voided
                        && i.PeriodFrom <= request.To && i.PeriodTo >= request.From)
            .Select(i => new { i.ArrangementId, i.Number, i.PeriodFrom, i.PeriodTo }).ToListAsync(ct);

        // Corrections carried over from earlier cycles: each goes to its arrangement, or (when it names none) to the first one billed.
        var pending = await db.BillingAdjustments.Where(a => a.ClientId == client.Id && a.Status == AdjustmentStatus.Pending).OrderBy(a => a.CreatedAt).ToListAsync(ct);
        var firstArrangement = arrangements.FirstOrDefault(a => formats.ContainsKey(a.BillingFormatId))?.Id;
        var waiting = pending.Count(a => a.ArrangementId is { } id && arrangements.All(x => x.Id != id));
        if (waiting > 0)
            issues.Add(new BillingIssue("adjustments-waiting",
                $"{waiting} carried-over adjustment(s) belong to arrangements not billed in this run; they wait for those arrangements.", false));

        var items = new List<PlanItem>();
        var previews = new List<ArrangementPreviewDto>();
        var matched = new HashSet<Guid>();
        foreach (var arrangement in arrangements)
        {
            if (!formats.TryGetValue(arrangement.BillingFormatId, out var format))
                continue;
            var pricing = ArrangementPricer.Build(arrangement, format, rows, request.From, request.To);
            var adjustments = pending.Where(a => a.ArrangementId == arrangement.Id || (a.ArrangementId is null && arrangement.Id == firstArrangement))
                .Select(a => new CarriedAdjustment(a, Guid.NewGuid())).ToList();
            if (adjustments.Count > 0)
            {
                // Priced as personnel amounts, keyed like manual adjustment lines so a later repricing treats them the same way.
                var groups = pricing.Request.Groups.Concat(adjustments.Select(a => new PricingGroupInput(
                    $"{InvoiceLineBuilder.AdjustmentPrefix}{a.LineId:N}", a.Adjustment.Description, 0, new RateInput(RateBasis.Hourly, 0),
                    FixedAmount: a.Adjustment.Amount))).ToList();
                pricing = pricing with { Request = pricing.Request with { Groups = groups } };
            }
            var arrangementIssues = pricing.Issues.ToList();
            if (adjustments.Count > 0)
                arrangementIssues.Add(new BillingIssue("adjustments",
                    $"{arrangement.Name}: includes {adjustments.Count} carried-over adjustment(s) totalling {adjustments.Sum(a => a.Adjustment.Amount):N2} (before fee and taxes).",
                    false, arrangement.Id));
            if (!format.IsActive)
                arrangementIssues.Add(new BillingIssue("format-off", $"{arrangement.Name}: its format '{format.Name}' is switched off.", true, arrangement.Id));
            foreach (var o in overlapping.Where(o => o.ArrangementId == arrangement.Id))
                arrangementIssues.Add(new BillingIssue("overlap",
                    $"{arrangement.Name}: invoice {o.Number ?? "(draft)"} already covers {o.PeriodFrom:MMM d}–{o.PeriodTo:MMM d, yyyy}. Void it first if it has to be replaced.", true, arrangement.Id));
            if (format.Method != PricingMethod.HolidayPremium)
                foreach (var r in pricing.RowsByGroup.Values.SelectMany(x => x))
                    matched.Add(r.Id);

            PricedResult? result = null;
            if (!arrangementIssues.Any(i => i.Blocking))
            {
                result = engine.Price(pricing.Request);
                if (result.Gross > 0)
                    items.Add(new PlanItem(arrangement, format, pricing, result, adjustments));
                else
                    arrangementIssues.Add(new BillingIssue("nothing-billable", $"{arrangement.Name}: the period comes to {result.Gross:N2}, so no invoice is made for it.", false, arrangement.Id));
            }

            previews.Add(new ArrangementPreviewDto(arrangement.Id, arrangement.Name, format.Name, format.Method, pricing.RecordCount, result, arrangementIssues));
        }

        var unmatched = needsAttendance ? rows.Count(r => !matched.Contains(r.Id)) : 0;
        if (unmatched > 0)
            issues.Add(new BillingIssue("unmatched-logs",
                $"{unmatched} verified time log(s) are not covered by any arrangement and will not be billed. Check the arrangements' sites, posts and shifts.", false));

        var canGenerate = !issues.Any(i => i.Blocking) && items.Count > 0 && previews.All(p => !p.Issues.Any(i => i.Blocking));
        var total = items.Sum(i => i.Result!.Gross);
        var preview = new BillingRunPreviewDto(client.Id, request.From, request.To, rows.Count, unmatched, previews, issues, canGenerate, total);
        return new Plan(client, profile, canGenerate ? items : [], preview);
    }

    /// <summary>
    /// The cycle reference: as typed; otherwise the one already used by this agency for the same period (the reference is the cycle number
    /// shared across clients); otherwise the next number of the agency's reference series.
    /// </summary>
    private async Task<string> ReferenceAsync(Actor actor, BillingRunRequest request, DateTime now, DateOnly today, CancellationToken ct)
    {
        var typed = Clean(request.ReferenceNo, 60);
        if (typed is not null)
            return typed;

        var samePeriod = await db.BillingRuns.Where(r => r.AgencyId == actor.AgencyId && r.PeriodFrom == request.From && r.PeriodTo == request.To)
            .OrderBy(r => r.CreatedAt).Select(r => r.ReferenceNo).FirstOrDefaultAsync(ct);
        if (samePeriod is not null)
            return samePeriod;

        var series = await db.NumberSeries.Where(s => s.AgencyId == actor.AgencyId && s.Purpose == NumberSeriesPurpose.Reference && s.IsActive && s.Mode == NumberingMode.Auto)
            .OrderBy(s => s.CreatedAt).FirstOrDefaultAsync(ct)
                     ?? throw new PortalException("Enter the reference number, or set up a reference numbering series to number billing cycles automatically.");
        return await NumberAllocator.NextAsync(db, series.Id, actor.AgencyId, today, now, ct);
    }

    /// <summary>The time logs the run prices, with their guard, site and post names and punches, keyed by log id.</summary>
    private async Task<Dictionary<Guid, AttendanceSnapshotRow>> AttendanceSnapshotAsync(IReadOnlyList<PlanItem> items, CancellationToken ct)
    {
        var ids = items.SelectMany(i => i.Pricing.RowsByGroup.Values.SelectMany(r => r)).Select(r => r.Id).Distinct().ToList();
        if (ids.Count == 0)
            return [];

        var records = await db.DtrRecords.Include(r => r.Punches).Where(r => ids.Contains(r.Id)).ToListAsync(ct);
        var guardIds = records.Select(r => r.GuardId).Distinct().ToList();
        var siteIds = records.Select(r => r.SiteId).Distinct().ToList();
        var postIds = records.Select(r => r.PostId).Distinct().ToList();
        var guards = await db.Guards.Where(g => guardIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, ct);
        var sites = await db.Sites.Where(s => siteIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var posts = await db.Posts.Where(p => postIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);

        return records.ToDictionary(r => r.Id, r =>
        {
            var guard = guards.GetValueOrDefault(r.GuardId);
            return new AttendanceSnapshotRow(string.Empty, r.WorkDate, sites.GetValueOrDefault(r.SiteId, "—"), posts.GetValueOrDefault(r.PostId, "—"), guard?.Code ?? "—",
                guard?.FullName ?? "—", r.ShiftName, r.TimeIn, r.TimeOut, r.RegularHours, r.OvertimeApproved ? r.OvertimeHours : 0, r.NightDiffHours, r.HolidayHours,
                r.LateMinutes, r.UndertimeMinutes, r.Punches.OrderBy(p => p.At).Select(p => new SnapshotPunch(p.At, p.Kind)).ToList(), r.Id,
                r.DayType, r.LegalHolidayHours, r.SpecialHolidayHours, r.OvertimeApproved ? r.HolidayOvertimeHours : 0, r.RestDayHours, r.Absent,
                r.LeaveHours, r.LeaveType, r.LeavePaid, r.ShiftKind, r.DeploymentRole, r.EventTag);
        });
    }

    private static InvoiceFormatSnapshot Snapshot(PlanItem item)
    {
        var f = item.Format;
        var a = item.Arrangement;
        var signatories = FormatDocument.ApplyOverrides(FormatDocument.ReadSignatories(f.SignatoriesJson), FormatDocument.ReadOverrides(a.SignatoryOverridesJson));
        return new InvoiceFormatSnapshot(f.Id, f.Name, f.Version, a.DocumentTitle ?? f.Title, a.Id, a.Name, a.ScopeLabel, item.Pricing.Request.Params, item.Pricing.Request.Fees,
            FormatDocument.ReadSections(f.SectionsJson), signatories, FormatDocument.ReadTerminology(f.TerminologyJson), item.Pricing.Groups);
    }

    private async Task<List<BillingRunDto>> MapAsync(IReadOnlyList<BillingRun> runs, string clientName, CancellationToken ct)
    {
        var runIds = runs.Select(r => r.Id).ToList();
        var invoices = await db.Invoices.Where(i => i.BillingRunId != null && runIds.Contains(i.BillingRunId.Value)).ToListAsync(ct);
        var today = LocalClock.Today(clock);
        return runs.Select(r =>
        {
            var mine = invoices.Where(i => i.BillingRunId == r.Id).OrderBy(i => i.CreatedAt).ToList();
            return new BillingRunDto(r.Id, r.ClientId, clientName, r.PeriodFrom, r.PeriodTo, r.ReferenceNo, r.Notes, r.CreatedBy, r.CreatedAt,
                mine.Select(i => InvoiceMapper.ToSummary(i, clientName, today)).ToList(), mine.Where(i => i.Status != InvoiceStatus.Voided).Sum(i => i.Total));
        }).ToList();
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private static string? Clean(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var v = value.Trim();
        return v.Length <= max ? v : v[..max];
    }
}
