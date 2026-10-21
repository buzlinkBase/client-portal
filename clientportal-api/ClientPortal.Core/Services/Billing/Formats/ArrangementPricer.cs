using System.Text.Json;
using ClientPortal.Core.Models;
using ClientPortal.Core.Services.Billing.Pricing;
using ClientPortal.Domain.Entities;

namespace ClientPortal.Core.Services.Billing.Formats;

public sealed record GroupSnapshot(string Key, string Label, decimal Headcount, RateBasis Basis, decimal Amount, decimal? AgencyFeeMonthly, decimal? DisplayRate);

/// <summary>The format and arrangement settings an invoice was priced with, kept on the invoice so later edits never change it.</summary>
public sealed record InvoiceFormatSnapshot(
    Guid FormatId,
    string FormatName,
    int Version,
    string Title,
    Guid ArrangementId,
    string ArrangementName,
    string? ScopeLabel,
    PricingParams Params,
    FeeRules Fees,
    IReadOnlyList<SectionConfig> Sections,
    IReadOnlyList<SignatorySlot> Signatories,
    IReadOnlyDictionary<string, string> Terminology,
    IReadOnlyList<GroupSnapshot> Groups);

/// <summary>The pricing input and its result, kept on the invoice for the statement of account and to recalculate after an adjustment.</summary>
public sealed record InvoiceComputation(PricingRequest Input, PricedResult Result)
{
    public string ToJson() => JsonSerializer.Serialize(this, FormatDocument.Json);

    public static InvoiceComputation? FromJson(string? json) =>
        string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<InvoiceComputation>(json, FormatDocument.Json);
}

/// <summary>A verified time log reduced to what pricing needs.</summary>
public sealed record AttendanceRow(
    Guid Id, Guid SiteId, Guid PostId, Guid GuardId, DateOnly WorkDate, string ShiftName, decimal RegularHours, decimal OvertimeHours, bool OvertimeApproved,
    decimal NightDiffHours, decimal HolidayHours);

/// <summary>An arrangement's pricing input for one period, the rows each group took, and the problems found.</summary>
public sealed record ArrangementPricing(
    PricingRequest Request,
    IReadOnlyDictionary<string, IReadOnlyList<AttendanceRow>> RowsByGroup,
    IReadOnlyList<GroupSnapshot> Groups,
    IReadOnlyList<BillingIssue> Issues)
{
    public int RecordCount => RowsByGroup.Values.Sum(r => r.Count);
    public bool Blocked => Issues.Any(i => i.Blocking);
}

/// <summary>
/// Builds the pricing input of an arrangement for a period: matches time logs to its groups (by site, post and shift; first group in
/// order wins), totals them, and picks each group's rate in force on the first day of the period. Pure, so matching rules are testable.
/// </summary>
public static class ArrangementPricer
{
    public static ArrangementPricing Build(BillingArrangement arrangement, BillingFormat format, IReadOnlyList<AttendanceRow> rows, DateOnly from, DateOnly to)
    {
        var p = PricingParams.From(format);
        var issues = new List<BillingIssue>();
        var periodDays = to.DayNumber - from.DayNumber + 1;
        var groups = arrangement.Groups.OrderBy(g => g.SortOrder).ThenBy(g => g.Code).ToList();
        if (groups.Count == 0)
            issues.Add(new BillingIssue("no-groups", $"{arrangement.Name}: add at least one billing line (group) to the arrangement.", true, arrangement.Id));

        var usesAttendance = format.Method != PricingMethod.Fixed;
        var holidayOnly = format.Method == PricingMethod.HolidayPremium;
        var byGroup = groups.ToDictionary(g => g.Id, _ => new List<AttendanceRow>());
        if (usesAttendance)
        {
            foreach (var row in rows)
            {
                if (arrangement.SiteId is { } scope && row.SiteId != scope)
                    continue;
                if (holidayOnly && row.HolidayHours <= 0)
                    continue;
                var group = groups.FirstOrDefault(g => Matches(g, row));
                if (group is not null)
                    byGroup[group.Id].Add(row);
            }
        }

        var inputs = new List<PricingGroupInput>();
        var snapshots = new List<GroupSnapshot>();
        var rowsByKey = new Dictionary<string, IReadOnlyList<AttendanceRow>>();
        foreach (var g in groups)
        {
            var rate = CurrentRate(g, from);
            if (rate is null)
            {
                issues.Add(new BillingIssue("no-rate", $"{arrangement.Name} / {g.Label}: no rate is in force on {from:MMM d, yyyy}.", true, arrangement.Id));
                continue;
            }
            if (format.AgencyFeeMode == AgencyFeeMode.FixedPerHeadMonthly && rate.AgencyFeeMonthly is null)
                issues.Add(new BillingIssue("no-fixed-fee", $"{arrangement.Name} / {g.Label}: the format bills a fixed agency fee, but the rate has none.", true, arrangement.Id));

            var matched = byGroup[g.Id];
            var actual = holidayOnly ? HolidayTotals(matched) : Totals(matched, p);
            var holidayDays = holidayOnly ? matched.Select(r => r.WorkDate).Distinct().Count() : 0;
            inputs.Add(new PricingGroupInput(g.Code, g.Label, rate.Headcount, new RateInput(rate.Basis, rate.Amount, rate.AgencyFeeMonthly), periodDays, actual,
                HolidayDays: holidayDays));
            snapshots.Add(new GroupSnapshot(g.Code, g.Label, rate.Headcount, rate.Basis, rate.Amount, rate.AgencyFeeMonthly, rate.DisplayRate));
            rowsByKey[g.Code] = matched;

            if (usesAttendance && !holidayOnly && matched.Count == 0)
            {
                var consequence = format.Method is PricingMethod.DailyActual or PricingMethod.HourlyActual
                    ? "so nothing is billed for it"
                    : "so the whole requirement is deducted as not rendered";
                issues.Add(new BillingIssue("no-attendance", $"{arrangement.Name} / {g.Label}: no time logs in this period, {consequence}.", false, arrangement.Id));
            }
        }

        if (holidayOnly && rowsByKey.Values.All(r => r.Count == 0))
            issues.Add(new BillingIssue("no-holiday-work", $"{arrangement.Name}: nobody worked on a holiday in this period.", false, arrangement.Id));

        return new ArrangementPricing(new PricingRequest(p, FeeRules.From(format), inputs), rowsByKey, snapshots, issues);
    }

    public static bool Matches(ArrangementGroup g, AttendanceRow row) =>
        (g.SiteId is null || g.SiteId == row.SiteId)
        && (g.PostId is null || g.PostId == row.PostId)
        && (string.IsNullOrWhiteSpace(g.ShiftName) || string.Equals(g.ShiftName.Trim(), row.ShiftName.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The rate in force on a date: the latest start on or before it; a correction entered later for the same start wins.</summary>
    public static ArrangementRate? CurrentRate(ArrangementGroup g, DateOnly on) =>
        g.Rates.Where(r => r.EffectiveFrom <= on).OrderByDescending(r => r.EffectiveFrom).ThenByDescending(r => r.CreatedAt).FirstOrDefault();

    /// <summary>Days are counted as regular hours / regular hours per day, as on the agencies' own statements (15 hrs = 1.88 days).</summary>
    public static WorkTotals Totals(IReadOnlyList<AttendanceRow> rows, PricingParams p)
    {
        var regular = rows.Sum(r => r.RegularHours);
        return new WorkTotals(
            p.RegularHoursPerDay > 0 ? regular / p.RegularHoursPerDay : 0,
            regular,
            rows.Where(r => r.OvertimeApproved).Sum(r => r.OvertimeHours),
            rows.Sum(r => r.HolidayHours),
            rows.Sum(r => r.NightDiffHours));
    }

    /// <summary>For holiday premiums: one guard-day per guard per holiday worked.</summary>
    public static WorkTotals HolidayTotals(IReadOnlyList<AttendanceRow> rows) =>
        new(rows.Select(r => (r.GuardId, r.WorkDate)).Distinct().Count(), HolidayHours: rows.Sum(r => r.HolidayHours));
}
