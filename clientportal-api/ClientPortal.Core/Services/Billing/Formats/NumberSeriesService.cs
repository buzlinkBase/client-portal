using System.Text.RegularExpressions;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services.Billing.Formats;

/// <summary>Renders numbering patterns: {seq} or {seq:6} (zero-padded), {yyyy}, {yy}, {MM}.</summary>
public static partial class NumberPattern
{
    [GeneratedRegex(@"\{seq(?::(\d{1,2}))?\}")]
    private static partial Regex SeqToken();

    public static string Render(string pattern, int value, DateOnly date) =>
        SeqToken().Replace(pattern, m => m.Groups[1].Success ? value.ToString().PadLeft(int.Parse(m.Groups[1].Value), '0') : value.ToString())
            .Replace("{yyyy}", date.Year.ToString("0000"))
            .Replace("{yy}", (date.Year % 100).ToString("00"))
            .Replace("{MM}", date.Month.ToString("00"));

    public static void Validate(string pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern) || pattern.Length > 40)
            throw new PortalException("Enter a number pattern of up to 40 characters.");
        if (!SeqToken().IsMatch(pattern))
            throw new PortalException("The pattern must contain {seq} (or {seq:6} for zero-padded numbers).");
        var rest = SeqToken().Replace(pattern, string.Empty).Replace("{yyyy}", string.Empty).Replace("{yy}", string.Empty).Replace("{MM}", string.Empty);
        if (rest.Contains('{') || rest.Contains('}'))
            throw new PortalException("The pattern has an unknown {token}. Use {seq}, {seq:6}, {yyyy}, {yy} or {MM}.");
    }
}

/// <summary>Takes the next number of a series. The caller saves; two allocations racing fail on the series' concurrency token and retry.</summary>
public static class NumberAllocator
{
    public static async Task<string> NextAsync(IPortalDb db, Guid seriesId, Guid agencyId, DateOnly today, DateTime now, CancellationToken ct)
    {
        var series = await db.NumberSeries.FirstOrDefaultAsync(s => s.Id == seriesId && s.AgencyId == agencyId, ct)
                     ?? throw new PortalException("The numbering series no longer exists.", 409);
        if (!series.IsActive)
            throw new PortalException($"The numbering series '{series.Name}' is switched off.", 409);
        if (series.Mode == NumberingMode.Manual)
            throw new PortalException($"'{series.Name}' is a manual series: enter the number yourself.", 409);

        if (series.ResetYearly && series.CurrentYear != today.Year)
        {
            series.CurrentYear = today.Year;
            series.NextValue = 1;
        }
        var number = NumberPattern.Render(series.Pattern, series.NextValue, today);
        series.NextValue++;
        series.Version = Guid.NewGuid();
        series.UpdatedAt = now;
        return number;
    }
}

public interface INumberSeriesService
{
    Task<IReadOnlyList<NumberSeriesDto>> ListAsync(Actor actor, CancellationToken ct = default);
    Task<NumberSeriesDto> CreateAsync(Actor actor, NumberSeriesRequest request, CancellationToken ct = default);
    Task<NumberSeriesDto> UpdateAsync(Actor actor, Guid id, NumberSeriesRequest request, CancellationToken ct = default);
}

public sealed class NumberSeriesService(IPortalDb db, IActivityRecorder activity, TimeProvider clock) : INumberSeriesService
{
    public async Task<IReadOnlyList<NumberSeriesDto>> ListAsync(Actor actor, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        var rows = await db.NumberSeries.Where(s => s.AgencyId == actor.AgencyId).OrderBy(s => s.Purpose).ThenBy(s => s.Name).ToListAsync(ct);
        var today = LocalClock.Today(clock);
        return rows.Select(s => Map(s, today)).ToList();
    }

    public async Task<NumberSeriesDto> CreateAsync(Actor actor, NumberSeriesRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        await ValidateAsync(actor, null, request, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var series = new NumberSeries { AgencyId = actor.AgencyId, CreatedAt = now };
        Apply(series, request, now);
        db.NumberSeries.Add(series);
        activity.Record(actor.AgencyId, Guid.Empty, actor.UserId, "billing.series-created", "number-series", series.Name, entityId: series.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return Map(series, LocalClock.Today(clock));
    }

    public async Task<NumberSeriesDto> UpdateAsync(Actor actor, Guid id, NumberSeriesRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var series = await db.NumberSeries.FirstOrDefaultAsync(s => s.Id == id && s.AgencyId == actor.AgencyId, ct) ?? throw new PortalException("Numbering series not found.", 404);
        await ValidateAsync(actor, id, request, ct);
        if (series.Purpose != request.Purpose && await db.Arrangements.AnyAsync(a => a.NumberSeriesId == id, ct))
            throw new PortalException("Arrangements use this series for invoice numbers, so its purpose cannot change.", 409);

        var now = clock.GetUtcNow().UtcDateTime;
        Apply(series, request, now);
        activity.Record(actor.AgencyId, Guid.Empty, actor.UserId, "billing.series-updated", "number-series", $"{series.Name}: next {series.NextValue}", entityId: series.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return Map(series, LocalClock.Today(clock));
    }

    private async Task ValidateAsync(Actor actor, Guid? id, NumberSeriesRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Trim().Length > 100)
            throw new PortalException("Enter a name of up to 100 characters.");
        NumberPattern.Validate(r.Pattern);
        if (r.NextValue is < 1 or > 999_999_999)
            throw new PortalException("The next number must be between 1 and 999,999,999.");
        var name = r.Name.Trim();
        if (await db.NumberSeries.AnyAsync(s => s.AgencyId == actor.AgencyId && s.Name == name && s.Id != id, ct))
            throw new PortalException($"A series named '{name}' already exists.", 409);
    }

    private void Apply(NumberSeries s, NumberSeriesRequest r, DateTime now)
    {
        s.Name = r.Name.Trim();
        s.Purpose = r.Purpose;
        s.Mode = r.Mode;
        s.Pattern = r.Pattern.Trim();
        s.NextValue = r.NextValue;
        s.ResetYearly = r.ResetYearly;
        s.CurrentYear ??= LocalClock.Today(clock).Year;
        s.IsActive = r.IsActive;
        s.Version = Guid.NewGuid();
        s.UpdatedAt = now;
    }

    private static NumberSeriesDto Map(NumberSeries s, DateOnly today)
    {
        var next = s.ResetYearly && s.CurrentYear != today.Year ? 1 : s.NextValue;
        var preview = s.Mode == NumberingMode.Manual ? "(typed by staff)" : NumberPattern.Render(s.Pattern, next, today);
        return new NumberSeriesDto(s.Id, s.Name, s.Purpose, s.Mode, s.Pattern, s.NextValue, s.ResetYearly, s.IsActive, preview);
    }
}
