using ClientPortal.Domain.Entities;

namespace ClientPortal.Core.Services.Billing.Pricing;

/// <summary>Agency fee, VAT and withholding rules of a billing format.</summary>
public sealed record FeeRules(
    AgencyFeeMode AgencyFeeMode = AgencyFeeMode.PercentOfBase,
    decimal AgencyFeeRate = 0,
    TaxBase VatBase = TaxBase.AgencyFee,
    decimal VatRate = 0.12m,
    TaxBase WithholdingBase = TaxBase.AgencyFee,
    decimal WithholdingRate = 0.02m,
    RoundingMode Rounding = RoundingMode.FullPrecision)
{
    public static FeeRules From(BillingFormat f) =>
        new(f.AgencyFeeMode, f.AgencyFeeRate, f.VatBase, f.VatRate, f.WithholdingBase, f.WithholdingRate, f.Rounding);
}

/// <summary>The pricing settings of a billing format.</summary>
public sealed record PricingParams(
    PricingMethod Method,

    /// <summary>The rate already includes the agency fee and VAT; the personnel amount is taken out of it.</summary>
    bool Inclusive = false,
    int CutoffsPerMonth = 2,
    decimal DaysPerMonth = 30,
    decimal HoursPerDay = 12,
    decimal RegularHoursPerDay = 8,
    decimal OvertimeMultiplier = 1,
    decimal HolidayMultiplier = 1,

    /// <summary>Night-differential premium as a fraction of the hourly rate (only the premium is added; night hours are already billed).</summary>
    decimal NightDiffRate = 0)
{
    public static PricingParams From(BillingFormat f) =>
        new(f.Method, f.Inclusive, f.CutoffsPerMonth, f.DaysPerMonth, f.HoursPerDay, f.RegularHoursPerDay, f.OvertimeMultiplier, f.HolidayMultiplier, f.NightDiffRate);
}

/// <summary>A contract rate for one group. <see cref="AgencyFeeMonthly"/> is used when the agency fee is a fixed amount per head.</summary>
public sealed record RateInput(RateBasis Basis, decimal Amount, decimal? AgencyFeeMonthly = null);

public sealed record WorkTotals(decimal Days = 0, decimal RegularHours = 0, decimal OvertimeHours = 0, decimal HolidayHours = 0, decimal NightDiffHours = 0)
{
    public static WorkTotals None { get; } = new();
}

/// <summary>
/// One priced group: a line of the billing summary, such as "Day shift", "Regular guard - night shift" or a store branch.
/// <see cref="PeriodDays"/> is the number of days the contract requires in the cutoff; <see cref="Actual"/> comes from verified attendance.
/// A group with a <see cref="FixedAmount"/> (a manual adjustment) skips the pricing method and adds that personnel amount as is.
/// </summary>
public sealed record PricingGroupInput(
    string Key,
    string Label,
    decimal Headcount,
    RateInput Rate,
    decimal PeriodDays = 0,
    WorkTotals? Actual = null,
    decimal AdditionalOvertimeHours = 0,
    decimal HolidayDays = 0,
    decimal? FixedAmount = null);

public sealed record PricingRequest(PricingParams Params, FeeRules Fees, IReadOnlyList<PricingGroupInput> Groups);

/// <summary>A computation line of a statement of account. Amounts are rounded for display; totals are computed by the rounding mode.</summary>
public sealed record PricedLine(string Code, string Label, decimal Amount, decimal? Quantity = null, string? Unit = null, decimal? Rate = null);

public sealed record PricedGroup(
    string Key,
    string Label,
    decimal Headcount,
    decimal HourlyRate,
    WorkTotals Required,
    WorkTotals Actual,
    IReadOnlyList<PricedLine> Lines,
    decimal Base,
    decimal AgencyFee,
    decimal Vat,
    decimal Gross,
    decimal Withholding,
    decimal Net);

/// <summary>The VAT breakdown printed on Philippine sales invoices.</summary>
public sealed record VatSales(decimal Vatable, decimal Exempt, decimal ZeroRated, decimal Vat);

/// <summary>
/// A priced billing. <see cref="Base"/> is the amount for personnel (the "total amount to guards"), <see cref="Gross"/> adds the agency
/// fee and VAT, and <see cref="Net"/> is what the client pays after withholding.
/// </summary>
public sealed record PricedResult(
    IReadOnlyList<PricedGroup> Groups,
    decimal Base,
    decimal AgencyFee,
    decimal Vat,
    decimal Gross,
    decimal Withholding,
    decimal Net,
    VatSales Sales);
