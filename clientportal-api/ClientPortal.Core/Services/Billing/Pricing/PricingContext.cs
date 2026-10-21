using ClientPortal.Domain.Entities;

namespace ClientPortal.Core.Services.Billing.Pricing;

/// <summary>A group while it is being priced. Values stay unrounded unless the rounding mode says otherwise.</summary>
public sealed class GroupWork(PricingGroupInput input)
{
    public PricingGroupInput Input { get; } = input;
    public WorkTotals Actual { get; } = input.Actual ?? WorkTotals.None;
    public WorkTotals Required { get; set; } = WorkTotals.None;
    public decimal HourlyRate { get; set; }
    public List<WorkLine> Lines { get; } = [];

    /// <summary>Set when the contract amount includes the agency fee and VAT; the decomposition step derives the personnel amount from it.</summary>
    public decimal? InclusiveAmount { get; set; }

    /// <summary>For per-day pricing that rounds unit rates: the days and the personnel amount per day.</summary>
    public decimal UnitQuantity { get; set; }

    public decimal UnitBase { get; set; }

    public decimal Base { get; set; }
    public decimal AgencyFee { get; set; }
    public decimal Vat { get; set; }
    public decimal Withholding { get; set; }

    /// <summary>The agency fee and VAT were already set (taken out of an inclusive amount).</summary>
    public bool FeesSet { get; set; }

    public decimal LinesTotal => Lines.Sum(l => l.Amount);
}

public sealed record WorkLine(string Code, string Label, decimal Amount, decimal? Quantity = null, string? Unit = null, decimal? Rate = null);

/// <summary>Shared state of one pricing run: the settings, the groups and the invoice totals.</summary>
public sealed class PricingContext(PricingParams parameters, FeeRules fees, IReadOnlyList<GroupWork> groups)
{
    public PricingParams Params { get; } = parameters;
    public FeeRules Fees { get; } = fees;
    public IReadOnlyList<GroupWork> Groups { get; } = groups;

    public decimal TotalBase { get; set; }
    public decimal TotalAgencyFee { get; set; }
    public decimal TotalVat { get; set; }
    public decimal TotalWithholding { get; set; }

    /// <summary>Rounds to centavos when every step is rounded; otherwise keeps full precision.</summary>
    public decimal Step(decimal value) => Fees.Rounding == RoundingMode.RoundEachStep ? Money(value) : value;

    public static decimal Money(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}

/// <summary>Converts a rate between monthly, daily and hourly using the format's days per month and hours per day.</summary>
public static class RateMath
{
    public static decimal Monthly(RateInput rate, PricingParams p) => rate.Basis switch
    {
        RateBasis.MonthlyPerHead => rate.Amount,
        RateBasis.DailyPerHead => rate.Amount * p.DaysPerMonth,
        _ => rate.Amount * p.HoursPerDay * p.DaysPerMonth,
    };

    public static decimal Daily(RateInput rate, PricingParams p) => rate.Basis switch
    {
        RateBasis.MonthlyPerHead => rate.Amount / Positive(p.DaysPerMonth),
        RateBasis.DailyPerHead => rate.Amount,
        _ => rate.Amount * p.HoursPerDay,
    };

    public static decimal Hourly(RateInput rate, PricingParams p) => rate.Basis switch
    {
        RateBasis.MonthlyPerHead => rate.Amount / Positive(p.DaysPerMonth) / Positive(p.HoursPerDay),
        RateBasis.DailyPerHead => rate.Amount / Positive(p.HoursPerDay),
        _ => rate.Amount,
    };

    private static decimal Positive(decimal value) =>
        value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value), "Days per month and hours per day must be positive.");
}
