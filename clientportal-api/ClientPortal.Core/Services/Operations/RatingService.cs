using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Core.Services.Billing;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services.Operations;

public interface IRatingService
{
    Task<RatingDto> SubmitAsync(Actor actor, SubmitRatingRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<RatingDto>> MineAsync(Actor actor, CancellationToken ct = default);
    Task<Scorecard> ScorecardAsync(Actor actor, Guid? clientId, string? fromPeriod, string? toPeriod, CancellationToken ct = default);
}

/// <summary>
/// Clients rate the service at one of their sites, or one guard, from 1 to 5 stars, once per person per target per month (rating again in the same
/// month replaces the earlier rating). The agency reads the results as a scorecard per site and per guard.
/// </summary>
public sealed class RatingService(IPortalDb db, TimeProvider clock) : IRatingService
{
    public async Task<RatingDto> SubmitAsync(Actor actor, SubmitRatingRequest request, CancellationToken ct = default)
    {
        await OpsAccess.RequireClientAsync(db, actor, Permissions.RatingsSubmit, PortalModule.Ratings, ct);
        if ((request.SiteId is null) == (request.GuardId is null))
            throw new PortalException("Rate either a site or a guard.");
        if (request.Stars is < 1 or > 5)
            throw new PortalException("Choose 1 to 5 stars.");
        var comment = request.Comment?.Trim();
        if (comment is { Length: > 1000 })
            throw new PortalException("Keep the comment under 1000 characters.");

        var today = LocalClock.Today(clock);
        string targetName;
        if (request.SiteId is { } siteId)
        {
            var allowed = await OpsAccess.SiteIdsAsync(db, actor, ct);
            if (!allowed.Contains(siteId))
                throw new PortalException("Site not found.", 404);
            targetName = (await db.Sites.FirstAsync(s => s.Id == siteId, ct)).Name;
        }
        else
        {
            var guardId = request.GuardId!.Value;
            if (!(await OpsAccess.GuardIdsAsync(db, actor, today, ct)).Contains(guardId))
                throw new PortalException("Guard not found.", 404);
            targetName = (await db.Guards.FirstAsync(g => g.Id == guardId, ct)).FullName;
        }

        var period = $"{today.Year}-{today.Month:D2}";
        var now = clock.GetUtcNow().UtcDateTime;
        var rating = await db.Ratings.FirstOrDefaultAsync(r => r.UserId == actor.UserId && r.SiteId == request.SiteId && r.GuardId == request.GuardId && r.Period == period, ct);
        if (rating is null)
        {
            rating = new Rating { AgencyId = actor.AgencyId, ClientId = actor.ClientId!.Value, SiteId = request.SiteId, GuardId = request.GuardId, Period = period, UserId = actor.UserId!.Value, CreatedAt = now };
            db.Ratings.Add(rating);
        }
        rating.Stars = request.Stars;
        rating.Comment = string.IsNullOrWhiteSpace(comment) ? null : comment;
        rating.UserName = actor.Name;
        rating.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return new RatingDto(rating.Id, rating.SiteId, rating.GuardId, targetName, rating.Period, rating.Stars, rating.Comment);
    }

    public async Task<IReadOnlyList<RatingDto>> MineAsync(Actor actor, CancellationToken ct = default)
    {
        await OpsAccess.RequireClientAsync(db, actor, Permissions.RatingsSubmit, PortalModule.Ratings, ct);
        var today = LocalClock.Today(clock);
        var period = $"{today.Year}-{today.Month:D2}";
        var rows = await db.Ratings.Where(r => r.UserId == actor.UserId && r.Period == period).ToListAsync(ct);
        var sites = await db.Sites.Where(s => s.ClientId == actor.ClientId).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var guards = await db.Guards.Where(g => g.ClientId == actor.ClientId).ToDictionaryAsync(g => g.Id, g => g.FullName, ct);
        return rows.Select(r => new RatingDto(r.Id, r.SiteId, r.GuardId, r.SiteId is { } s ? sites.GetValueOrDefault(s, "—") : guards.GetValueOrDefault(r.GuardId!.Value, "—"), r.Period, r.Stars, r.Comment)).ToList();
    }

    public async Task<Scorecard> ScorecardAsync(Actor actor, Guid? clientId, string? fromPeriod, string? toPeriod, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.OperationsView);
        var q = db.Ratings.Where(r => r.AgencyId == actor.AgencyId);
        if (clientId is { } c) q = q.Where(r => r.ClientId == c);
        if (!string.IsNullOrEmpty(fromPeriod)) q = q.Where(r => string.Compare(r.Period, fromPeriod) >= 0);
        if (!string.IsNullOrEmpty(toPeriod)) q = q.Where(r => string.Compare(r.Period, toPeriod) <= 0);
        var ratings = await q.ToListAsync(ct);

        var siteIds = ratings.Where(r => r.SiteId != null).Select(r => r.SiteId!.Value).Distinct().ToList();
        var guardIds = ratings.Where(r => r.GuardId != null).Select(r => r.GuardId!.Value).Distinct().ToList();
        var clientIds = ratings.Select(r => r.ClientId).Distinct().ToList();
        var sites = await db.Sites.Where(s => siteIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var guards = await db.Guards.Where(g => guardIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.FullName, ct);
        var clients = await db.Clients.Where(x => clientIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);

        string Kind(Rating r) => r.SiteId is not null ? "Site" : "Guard";
        Guid Target(Rating r) => r.SiteId ?? r.GuardId!.Value;
        string Name(Rating r) => r.SiteId is { } s ? sites.GetValueOrDefault(s, "—") : guards.GetValueOrDefault(r.GuardId!.Value, "—");

        var rows = ratings.GroupBy(r => (Kind(r), Target(r))).Select(g =>
        {
            var first = g.First();
            var months = g.GroupBy(r => r.Period).OrderBy(m => m.Key).Select(m => new ScoreMonth(m.Key, Math.Round((decimal)m.Average(r => r.Stars), 2), m.Count())).ToList();
            return new ScorecardRow(g.Key.Item1, g.Key.Item2, Name(first), clients.GetValueOrDefault(first.ClientId, "—"), Math.Round((decimal)g.Average(r => r.Stars), 2), g.Count(), months);
        }).OrderBy(r => r.Average).ThenBy(r => r.Name).ToList();

        var comments = ratings.Where(r => !string.IsNullOrWhiteSpace(r.Comment)).OrderByDescending(r => r.UpdatedAt).Take(50)
            .Select(r => new ScoreComment(Kind(r), Name(r), clients.GetValueOrDefault(r.ClientId, "—"), r.Stars, r.Comment!, r.UserName, r.Period)).ToList();
        return new Scorecard(rows, comments);
    }
}
