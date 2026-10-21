using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services.Billing.Formats;

public interface IArrangementService
{
    Task<IReadOnlyList<ArrangementDto>> ListAsync(Actor actor, Guid clientId, CancellationToken ct = default);
    Task<ArrangementDto> GetAsync(Actor actor, Guid id, CancellationToken ct = default);
    Task<ArrangementDto> CreateAsync(Actor actor, Guid clientId, ArrangementRequest request, CancellationToken ct = default);
    Task<ArrangementDto> UpdateAsync(Actor actor, Guid id, ArrangementRequest request, CancellationToken ct = default);
    Task<ArrangementDto> AddRateAsync(Actor actor, Guid groupId, ArrangementRateRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<PostOptionDto>> ListPostsAsync(Actor actor, Guid clientId, CancellationToken ct = default);
}

/// <summary>
/// The ways a client is billed. Each arrangement uses a billing format and has groups (the lines of its billing summary), each with
/// contracted headcount and rates that change only by adding a newer rate.
/// </summary>
public sealed class ArrangementService(IPortalDb db, IActivityRecorder activity, TimeProvider clock) : IArrangementService
{
    public const int MaxGroups = 40;

    public async Task<IReadOnlyList<ArrangementDto>> ListAsync(Actor actor, Guid clientId, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        var arrangements = await Query().Where(a => a.ClientId == client.Id).OrderBy(a => a.SortOrder).ThenBy(a => a.Name).ToListAsync(ct);
        return await MapAsync(arrangements, ct);
    }

    public async Task<ArrangementDto> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        return (await MapAsync([await LoadAsync(actor, id, ct)], ct))[0];
    }

    public async Task<ArrangementDto> CreateAsync(Actor actor, Guid clientId, ArrangementRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        var now = Now();
        var arrangement = new BillingArrangement { AgencyId = client.AgencyId, ClientId = client.Id, CreatedAt = now };
        await ApplyAsync(actor, arrangement, request, now, isNew: true, ct);
        db.Arrangements.Add(arrangement);
        activity.Record(client.AgencyId, client.Id, actor.UserId, "billing.arrangement-created", "arrangement", arrangement.Name, entityId: arrangement.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return await GetAsync(actor, arrangement.Id, ct);
    }

    public async Task<ArrangementDto> UpdateAsync(Actor actor, Guid id, ArrangementRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var arrangement = await LoadAsync(actor, id, ct);
        await ApplyAsync(actor, arrangement, request, Now(), isNew: false, ct);
        activity.Record(arrangement.AgencyId, arrangement.ClientId, actor.UserId, "billing.arrangement-updated", "arrangement", arrangement.Name, entityId: arrangement.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        db.ResetTracking();
        return await GetAsync(actor, id, ct);
    }

    public async Task<ArrangementDto> AddRateAsync(Actor actor, Guid groupId, ArrangementRateRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var group = await db.ArrangementGroups.FirstOrDefaultAsync(g => g.Id == groupId && g.AgencyId == actor.AgencyId, ct) ?? throw new PortalException("Billing line not found.", 404);
        var arrangement = await LoadAsync(actor, group.ArrangementId, ct);
        if (request.Amount <= 0)
            throw new PortalException("The rate must be more than zero.");
        if (request.Headcount is < 0 or > 10_000)
            throw new PortalException("Headcount must be between 0 and 10,000.");
        if (request.AgencyFeeMonthly is < 0 || request.DisplayRate is <= 0)
            throw new PortalException("The fixed agency fee cannot be negative, and the printed rate must be more than zero.");

        var now = Now();
        var rate = new ArrangementRate
        {
            AgencyId = group.AgencyId, GroupId = group.Id, Headcount = request.Headcount, Basis = request.Basis, Amount = request.Amount,
            AgencyFeeMonthly = request.AgencyFeeMonthly, DisplayRate = request.DisplayRate, EffectiveFrom = request.EffectiveFrom, CreatedBy = actor.Name,
            CreatedAt = now, UpdatedAt = now,
        };
        db.ArrangementRates.Add(rate);
        activity.Record(arrangement.AgencyId, arrangement.ClientId, actor.UserId, "billing.arrangement-rate-added", "arrangement",
            $"{arrangement.Name} / {group.Label}: {request.Headcount} x {request.Amount:N2} {request.Basis} from {request.EffectiveFrom:yyyy-MM-dd}", entityId: arrangement.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        db.ResetTracking();
        return await GetAsync(actor, arrangement.Id, ct);
    }

    /// <summary>The client's posts, for narrowing a billing line to one post.</summary>
    public async Task<IReadOnlyList<PostOptionDto>> ListPostsAsync(Actor actor, Guid clientId, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        var sites = await db.Sites.Where(s => s.ClientId == client.Id).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var posts = await db.Posts.Where(p => p.ClientId == client.Id).ToListAsync(ct);
        return posts.Select(p => new PostOptionDto(p.Id, p.SiteId, sites.GetValueOrDefault(p.SiteId, "—"), p.Code, p.Name))
            .OrderBy(p => p.SiteName).ThenBy(p => p.Name).ToList();
    }

    // ---- helpers -------------------------------------------------------------------------------------------------

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private IQueryable<BillingArrangement> Query() => db.Arrangements.Include(a => a.Groups).ThenInclude(g => g.Rates);

    private async Task<BillingArrangement> LoadAsync(Actor actor, Guid id, CancellationToken ct) =>
        await Query().FirstOrDefaultAsync(a => a.Id == id && a.AgencyId == actor.AgencyId, ct) ?? throw new PortalException("Arrangement not found.", 404);

    private async Task ApplyAsync(Actor actor, BillingArrangement a, ArrangementRequest r, DateTime now, bool isNew, CancellationToken ct)
    {
        var name = (r.Name ?? string.Empty).Trim();
        if (name.Length is 0 or > 100)
            throw new PortalException("Enter the arrangement's name (up to 100 characters).");
        if (await db.Arrangements.AnyAsync(x => x.ClientId == a.ClientId && x.Name == name && x.Id != a.Id, ct))
            throw new PortalException($"This client already has an arrangement named '{name}'.", 409);

        var format = await db.BillingFormats.FirstOrDefaultAsync(f => f.Id == r.BillingFormatId && f.AgencyId == actor.AgencyId, ct)
                     ?? throw new PortalException("Billing format not found.", 404);
        if (!format.IsActive && (isNew || a.BillingFormatId != format.Id))
            throw new PortalException($"The format '{format.Name}' is switched off.", 409);
        if (r.SiteId is { } siteId && !await db.Sites.AnyAsync(s => s.Id == siteId && s.ClientId == a.ClientId, ct))
            throw new PortalException("Site not found.", 404);
        if (r.NumberSeriesId is { } seriesId
            && !await db.NumberSeries.AnyAsync(s => s.Id == seriesId && s.AgencyId == actor.AgencyId && s.Purpose == NumberSeriesPurpose.Invoice, ct))
            throw new PortalException("Choose an invoice numbering series.", 404);

        a.Name = name;
        a.BillingFormatId = format.Id;
        a.SiteId = r.SiteId;
        a.ScopeLabel = Clean(r.ScopeLabel, 100);
        a.DocumentTitle = Clean(r.DocumentTitle, 120);
        a.NumberSeriesId = r.NumberSeriesId;
        var overrides = FormatDocument.ValidateOverrides(r.SignatoryOverrides);
        a.SignatoryOverridesJson = overrides.Count == 0 ? null : FormatDocument.Write(overrides);
        a.SortOrder = r.SortOrder;
        a.IsActive = r.IsActive;
        a.UpdatedAt = now;

        await ApplyGroupsAsync(a, r.Groups ?? [], now, ct);
    }

    /// <summary>Adds, updates and removes groups. A removed group's rates go with it; invoices already made keep their own copy.</summary>
    private async Task ApplyGroupsAsync(BillingArrangement a, IReadOnlyList<ArrangementGroupRequest> requested, DateTime now, CancellationToken ct)
    {
        if (requested.Count > MaxGroups)
            throw new PortalException($"An arrangement can have at most {MaxGroups} billing lines.");
        var codes = requested.Select(g => (g.Code ?? string.Empty).Trim().ToUpperInvariant()).ToList();
        if (codes.Any(c => c.Length is 0 or > 20))
            throw new PortalException("Every billing line needs a short code (up to 20 characters), such as DS or NS.");
        if (codes.Distinct().Count() != codes.Count)
            throw new PortalException("Two billing lines have the same code.");

        var siteIds = requested.Where(g => g.SiteId is not null).Select(g => g.SiteId!.Value).Distinct().ToList();
        if (siteIds.Count > 0 && await db.Sites.CountAsync(s => siteIds.Contains(s.Id) && s.ClientId == a.ClientId, ct) != siteIds.Count)
            throw new PortalException("A billing line refers to a site of another client.", 404);
        var postIds = requested.Where(g => g.PostId is not null).Select(g => g.PostId!.Value).Distinct().ToList();
        if (postIds.Count > 0 && await db.Posts.CountAsync(p => postIds.Contains(p.Id) && p.ClientId == a.ClientId, ct) != postIds.Count)
            throw new PortalException("A billing line refers to a post of another client.", 404);

        var keep = requested.Where(g => g.Id is not null).Select(g => g.Id!.Value).ToHashSet();
        foreach (var removed in a.Groups.Where(g => !keep.Contains(g.Id)).ToList())
        {
            db.ArrangementRates.RemoveRange(removed.Rates);
            db.ArrangementGroups.Remove(removed);
            a.Groups.Remove(removed);
        }

        for (var i = 0; i < requested.Count; i++)
        {
            var r = requested[i];
            var label = (r.Label ?? string.Empty).Trim();
            if (label.Length is 0 or > 120)
                throw new PortalException("Every billing line needs a label (up to 120 characters).");

            ArrangementGroup group;
            if (r.Id is { } id)
            {
                group = a.Groups.FirstOrDefault(g => g.Id == id) ?? throw new PortalException("Billing line not found.", 404);
            }
            else
            {
                group = new ArrangementGroup { AgencyId = a.AgencyId, ArrangementId = a.Id, CreatedAt = now };
                // Added through the DbSet: a new child with a preset key attached only via the parent's list is taken for an existing row.
                db.ArrangementGroups.Add(group);
                a.Groups.Add(group);
            }

            group.SortOrder = i;
            group.Code = codes[i];
            group.Label = label;
            group.SiteId = r.SiteId;
            group.PostId = r.PostId;
            group.ShiftName = Clean(r.ShiftName, 60);
            group.UpdatedAt = now;
        }
    }

    private async Task<List<ArrangementDto>> MapAsync(IReadOnlyList<BillingArrangement> arrangements, CancellationToken ct)
    {
        var formatIds = arrangements.Select(a => a.BillingFormatId).Distinct().ToList();
        var formats = await db.BillingFormats.Where(f => formatIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, ct);
        var seriesIds = arrangements.Where(a => a.NumberSeriesId != null).Select(a => a.NumberSeriesId!.Value).Distinct().ToList();
        var series = await db.NumberSeries.Where(s => seriesIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var siteIds = arrangements.SelectMany(a => a.Groups.Select(g => g.SiteId).Append(a.SiteId)).Where(s => s != null).Select(s => s!.Value).Distinct().ToList();
        var sites = await db.Sites.Where(s => siteIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var postIds = arrangements.SelectMany(a => a.Groups).Where(g => g.PostId != null).Select(g => g.PostId!.Value).Distinct().ToList();
        var posts = await db.Posts.Where(p => postIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var today = LocalClock.Today(clock);

        return arrangements.Select(a =>
        {
            var format = formats.GetValueOrDefault(a.BillingFormatId);
            var groups = a.Groups.OrderBy(g => g.SortOrder).Select(g =>
            {
                var rates = g.Rates.OrderByDescending(r => r.EffectiveFrom).ThenByDescending(r => r.CreatedAt).Select(MapRate).ToList();
                var current = ArrangementPricer.CurrentRate(g, today) is { } c ? MapRate(c) : null;
                return new ArrangementGroupDto(g.Id, g.SortOrder, g.Code, g.Label, g.SiteId, g.SiteId is { } s ? sites.GetValueOrDefault(s) : null, g.PostId,
                    g.PostId is { } p ? posts.GetValueOrDefault(p) : null, g.ShiftName, current, rates);
            }).ToList();
            return new ArrangementDto(a.Id, a.ClientId, a.Name, a.BillingFormatId, format?.Name ?? "—", format?.Method ?? default, a.SiteId,
                a.SiteId is { } site ? sites.GetValueOrDefault(site) : null, a.ScopeLabel, a.DocumentTitle, a.NumberSeriesId,
                a.NumberSeriesId is { } ns ? series.GetValueOrDefault(ns) : null, FormatDocument.ReadOverrides(a.SignatoryOverridesJson), a.SortOrder, a.IsActive, groups);
        }).ToList();
    }

    private static ArrangementRateDto MapRate(ArrangementRate r) =>
        new(r.Id, r.Headcount, r.Basis, r.Amount, r.AgencyFeeMonthly, r.DisplayRate, r.EffectiveFrom, r.CreatedBy, r.CreatedAt);

    private static string? Clean(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var v = value.Trim();
        return v.Length <= max ? v : v[..max];
    }
}
