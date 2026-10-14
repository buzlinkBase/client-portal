using ClientPortal.Core.Abstractions;
using ClientPortal.Domain.Entities;

namespace ClientPortal.Core.Services.Billing;

/// <summary>One verified time log, reduced to what is priced.</summary>
public sealed record BillableRecord(
    Guid SiteId, string SiteName, string ShiftName, DateOnly WorkDate, decimal Regular, decimal Overtime, decimal NightDiff, decimal Holiday);

public sealed record BilledLine(
    InvoiceLineKind Kind, string Description, Guid SiteId, string ShiftName, decimal Quantity, decimal UnitRate, decimal Amount);

public sealed record BillingResult(IReadOnlyList<BilledLine> Lines, decimal Subtotal, decimal VatAmount, decimal Total, decimal WithholdingExpected);

/// <summary>
/// Prices verified time logs. Pure (no database), so every pricing rule is testable.
/// Every contract rate is turned into an hourly equivalent, then:
///   regular hours   x hourly
///   overtime hours  x hourly x overtime multiplier
///   night-diff hrs  x hourly x night-diff premium   (night hours are part of the hours above, so only the premium is added)
///   holiday hours   x hourly x (1 + holiday premium) (holiday hours are base hours kept apart from regular hours)
/// Hours that were not worked are not billed, so an unmanned shift costs the client nothing.
/// </summary>
public static class BillingCalculator
{
    public static BillingResult Calculate(ClientBillingProfile profile, IReadOnlyList<ContractRate> rates, IReadOnlyList<BillableRecord> records)
    {
        var missing = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var buckets = new Dictionary<(Guid Site, string Shift, Guid RateId), Bucket>();

        foreach (var r in records)
        {
            var rate = ResolveRate(rates, r.SiteId, r.ShiftName, r.WorkDate);
            if (rate is null)
            {
                missing.Add($"{r.SiteName} / {r.ShiftName}");
                continue;
            }

            var key = (r.SiteId, r.ShiftName, rate.Id);
            if (!buckets.TryGetValue(key, out var b))
                buckets[key] = b = new Bucket(r.SiteName, HourlyEquivalent(rate));
            b.Regular += r.Regular;
            b.Overtime += r.Overtime;
            b.NightDiff += r.NightDiff;
            b.Holiday += r.Holiday;
        }

        if (missing.Count > 0)
            throw new PortalException($"No contract rate covers: {string.Join("; ", missing)}. Add a rate that applies to these dates, then generate again.", 409);

        var lines = new List<BilledLine>();
        foreach (var ((site, shift, _), b) in buckets.OrderBy(x => x.Value.SiteName).ThenBy(x => x.Key.Shift))
        {
            var label = $"{b.SiteName} - {shift}";
            AddLine(lines, InvoiceLineKind.Regular, $"{label}: regular hours", site, shift, b.Regular, b.Hourly);
            AddLine(lines, InvoiceLineKind.Overtime, $"{label}: overtime hours", site, shift, b.Overtime, b.Hourly * profile.OvertimeMultiplier);
            AddLine(lines, InvoiceLineKind.NightDiff, $"{label}: night differential", site, shift, b.NightDiff, b.Hourly * profile.NightDiffPremium);
            AddLine(lines, InvoiceLineKind.Holiday, $"{label}: holiday hours", site, shift, b.Holiday, b.Hourly * (1 + profile.HolidayPremium));
        }

        return Totals(profile, lines);
    }

    /// <summary>Totals for a set of lines (also used after a manual adjustment is added or removed).</summary>
    public static BillingResult Totals(ClientBillingProfile profile, IReadOnlyList<BilledLine> lines)
    {
        var subtotal = Money(lines.Sum(l => l.Amount));
        var vat = Money(subtotal * profile.VatRate);
        return new BillingResult(lines, subtotal, vat, subtotal + vat, Money(subtotal * profile.WithholdingRate));
    }

    /// <summary>
    /// The rate in force on a date: among rates that have started, the most specific one (site and shift, then site, then shift, then
    /// the client-wide rate), and among equally specific ones the latest start.
    /// </summary>
    public static ContractRate? ResolveRate(IReadOnlyList<ContractRate> rates, Guid siteId, string shift, DateOnly date) =>
        rates.Where(r => r.EffectiveFrom <= date
                         && (r.SiteId is null || r.SiteId == siteId)
                         && (r.ShiftName is null || string.Equals(r.ShiftName, shift, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(r => (r.SiteId is not null ? 2 : 0) + (r.ShiftName is not null ? 1 : 0))
            .ThenByDescending(r => r.EffectiveFrom)
            .ThenByDescending(r => r.CreatedAt) // a correction entered later for the same start date wins
            .FirstOrDefault();

    public static decimal HourlyEquivalent(ContractRate rate) => rate.Unit switch
    {
        RateUnit.PerHour => rate.Amount,
        RateUnit.PerDay => rate.Amount / Positive(rate.HoursPerDay, 12),
        _ => rate.Amount / (Positive(rate.DaysPerMonth, 26) * Positive(rate.HoursPerDay, 12)),
    };

    public static decimal Money(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static decimal Positive(decimal value, decimal fallback) => value > 0 ? value : fallback;

    private static void AddLine(List<BilledLine> lines, InvoiceLineKind kind, string description, Guid site, string shift, decimal quantity, decimal unitRate)
    {
        if (quantity <= 0)
            return;
        var unit = Math.Round(unitRate, 4);
        lines.Add(new BilledLine(kind, description, site, shift, Math.Round(quantity, 2), unit, Money(Math.Round(quantity, 2) * unit)));
    }

    private sealed class Bucket(string siteName, decimal hourly)
    {
        public string SiteName { get; } = siteName;
        public decimal Hourly { get; } = hourly;
        public decimal Regular { get; set; }
        public decimal Overtime { get; set; }
        public decimal NightDiff { get; set; }
        public decimal Holiday { get; set; }
    }
}
