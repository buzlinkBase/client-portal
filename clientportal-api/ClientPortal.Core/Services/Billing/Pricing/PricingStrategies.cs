using ClientPortal.Domain.Entities;

namespace ClientPortal.Core.Services.Billing.Pricing;

/// <summary>Turns one group's contract rate and attendance into computation lines (Strategy pattern, one per pricing method).</summary>
public interface IPricingStrategy
{
    PricingMethod Method { get; }
    void Price(PricingContext ctx, GroupWork group);
}

internal static class StrategySupport
{
    public static void Add(PricingContext ctx, GroupWork g, string code, string label, decimal amount, decimal? quantity = null, string? unit = null, decimal? rate = null)
    {
        if (amount == 0 && quantity is null or 0)
            return;
        g.Lines.Add(new WorkLine(code, label, ctx.Step(amount), quantity, unit, rate));
    }

    /// <summary>The lines add up to the personnel amount, or to the all-in amount when the rate includes the fee and VAT.</summary>
    public static void Settle(PricingContext ctx, GroupWork g)
    {
        if (ctx.Params.Inclusive)
            g.InclusiveAmount = g.LinesTotal;
        else
            g.Base = g.LinesTotal;
    }

    public static decimal CutoffDays(PricingParams p, PricingGroupInput input) =>
        input.PeriodDays > 0 ? input.PeriodDays : p.DaysPerMonth / Math.Max(1, p.CutoffsPerMonth);

    /// <summary>Billed hours beyond the regular and overtime hours: holidays and the night-differential premium.</summary>
    public static void AddPremiumHours(PricingContext ctx, GroupWork g)
    {
        var p = ctx.Params;
        if (g.Actual.HolidayHours > 0)
            Add(ctx, g, "holiday-hours", "Holiday hours", g.Actual.HolidayHours * g.HourlyRate * p.HolidayMultiplier, g.Actual.HolidayHours, "hrs", g.HourlyRate * p.HolidayMultiplier);
        if (g.Actual.NightDiffHours > 0 && p.NightDiffRate > 0)
            Add(ctx, g, "night-diff", "Night differential", g.Actual.NightDiffHours * g.HourlyRate * p.NightDiffRate, g.Actual.NightDiffHours, "hrs", g.HourlyRate * p.NightDiffRate);
    }
}

/// <summary>
/// Template Method for contract (manning-based) pricing: contracted headcount x monthly rate per cutoff, then a step that
/// compares required and actual hours, then approved additional overtime. Hours are priced at monthly / days per month / hours per day.
/// </summary>
public abstract class ContractStrategyBase : IPricingStrategy
{
    public abstract PricingMethod Method { get; }

    public void Price(PricingContext ctx, GroupWork g)
    {
        var p = ctx.Params;
        var input = g.Input;
        var monthly = RateMath.Monthly(input.Rate, p);
        var days = StrategySupport.CutoffDays(p, input);
        var overtimePerDay = Math.Max(0, p.HoursPerDay - p.RegularHoursPerDay);

        g.HourlyRate = RateMath.Hourly(input.Rate, p);
        g.Required = new WorkTotals(input.Headcount * days, input.Headcount * days * p.RegularHoursPerDay, input.Headcount * days * overtimePerDay);

        StrategySupport.Add(ctx, g, "contract", $"Contract rate ({monthly:N2}/{p.CutoffsPerMonth})", input.Headcount * monthly / p.CutoffsPerMonth, g.Required.Days, "days", monthly);
        AddAttendanceLines(ctx, g);
        if (input.AdditionalOvertimeHours > 0)
        {
            var rate = g.HourlyRate * p.OvertimeMultiplier;
            StrategySupport.Add(ctx, g, "additional-overtime", "Additional overtime", input.AdditionalOvertimeHours * rate, input.AdditionalOvertimeHours, "hrs", rate);
        }
        StrategySupport.AddPremiumHours(ctx, g);
        StrategySupport.Settle(ctx, g);
    }

    protected abstract void AddAttendanceLines(PricingContext ctx, GroupWork g);
}

/// <summary>Bills the contract and deducts hours not rendered; hours worked beyond the requirement are not billed unless approved as additional overtime.</summary>
public sealed class ContractDeductionStrategy : ContractStrategyBase
{
    public override PricingMethod Method => PricingMethod.ContractDeduction;

    protected override void AddAttendanceLines(PricingContext ctx, GroupWork g)
    {
        var shortRegular = Math.Max(0, g.Required.RegularHours - g.Actual.RegularHours);
        var shortOvertime = Math.Max(0, g.Required.OvertimeHours - g.Actual.OvertimeHours);
        if (shortRegular > 0)
            StrategySupport.Add(ctx, g, "less-regular", "Less: late/absent/undertime hours", -shortRegular * g.HourlyRate, shortRegular, "hrs", g.HourlyRate);
        if (shortOvertime > 0)
            StrategySupport.Add(ctx, g, "less-overtime", "Less: overtime hours not rendered", -shortOvertime * g.HourlyRate, shortOvertime, "hrs", g.HourlyRate);
    }
}

/// <summary>Bills the contract, then adds or deducts the difference between actual and required hours (regular and overtime together).</summary>
public sealed class RequiredVsActualStrategy : ContractStrategyBase
{
    public override PricingMethod Method => PricingMethod.RequiredVsActual;

    protected override void AddAttendanceLines(PricingContext ctx, GroupWork g)
    {
        var difference = g.Actual.RegularHours - g.Required.RegularHours + (g.Actual.OvertimeHours - g.Required.OvertimeHours);
        if (difference != 0)
            StrategySupport.Add(ctx, g, "add-less", "Add/(less): additional hours or late/undertime/absent", difference * g.HourlyRate, difference, "hrs", g.HourlyRate);
    }
}

/// <summary>Days actually worked x daily rate, plus overtime and premium hours at the hourly equivalent.</summary>
public sealed class DailyActualStrategy : IPricingStrategy
{
    public PricingMethod Method => PricingMethod.DailyActual;

    public void Price(PricingContext ctx, GroupWork g)
    {
        var p = ctx.Params;
        var daily = RateMath.Daily(g.Input.Rate, p);
        g.HourlyRate = RateMath.Hourly(g.Input.Rate, p);
        g.Required = new WorkTotals(g.Input.Headcount * StrategySupport.CutoffDays(p, g.Input));
        g.UnitQuantity = g.Actual.Days;
        g.UnitBase = daily;

        StrategySupport.Add(ctx, g, "days", "Days worked", g.Actual.Days * daily, g.Actual.Days, "days", daily);
        if (g.Actual.OvertimeHours > 0)
        {
            var rate = g.HourlyRate * p.OvertimeMultiplier;
            StrategySupport.Add(ctx, g, "overtime", "Overtime hours", g.Actual.OvertimeHours * rate, g.Actual.OvertimeHours, "hrs", rate);
        }
        StrategySupport.AddPremiumHours(ctx, g);
        StrategySupport.Settle(ctx, g);
    }
}

/// <summary>Hours actually worked x hourly rate. Regular and overtime hours share one line when overtime is billed at the same rate.</summary>
public sealed class HourlyActualStrategy : IPricingStrategy
{
    public PricingMethod Method => PricingMethod.HourlyActual;

    public void Price(PricingContext ctx, GroupWork g)
    {
        var p = ctx.Params;
        g.HourlyRate = RateMath.Hourly(g.Input.Rate, p);
        var regular = g.Actual.RegularHours;
        var overtime = g.Actual.OvertimeHours;

        if (p.OvertimeMultiplier == 1)
        {
            StrategySupport.Add(ctx, g, "hours", "Hours rendered", (regular + overtime) * g.HourlyRate, regular + overtime, "hrs", g.HourlyRate);
        }
        else
        {
            StrategySupport.Add(ctx, g, "hours", "Regular hours", regular * g.HourlyRate, regular, "hrs", g.HourlyRate);
            if (overtime > 0)
                StrategySupport.Add(ctx, g, "overtime", "Overtime hours", overtime * g.HourlyRate * p.OvertimeMultiplier, overtime, "hrs", g.HourlyRate * p.OvertimeMultiplier);
        }
        StrategySupport.AddPremiumHours(ctx, g);
        StrategySupport.Settle(ctx, g);
    }
}

/// <summary>A fixed amount per unit per cutoff (K9 teams, equipment, flat service fees).</summary>
public sealed class FixedStrategy : IPricingStrategy
{
    public PricingMethod Method => PricingMethod.Fixed;

    public void Price(PricingContext ctx, GroupWork g)
    {
        var p = ctx.Params;
        var monthly = RateMath.Monthly(g.Input.Rate, p);
        StrategySupport.Add(ctx, g, "fixed", $"Contract rate ({monthly:N2}/{p.CutoffsPerMonth})", g.Input.Headcount * monthly / p.CutoffsPerMonth, g.Input.Headcount, "units", monthly);
        StrategySupport.Settle(ctx, g);
    }
}

/// <summary>Holiday premium: guard-days worked on the holiday (or contracted headcount x holiday days) x premium per day.</summary>
public sealed class HolidayPremiumStrategy : IPricingStrategy
{
    public PricingMethod Method => PricingMethod.HolidayPremium;

    public void Price(PricingContext ctx, GroupWork g)
    {
        var p = ctx.Params;
        var perDay = RateMath.Daily(g.Input.Rate, p);
        var guardDays = g.Actual.Days > 0 ? g.Actual.Days : g.Input.Headcount * g.Input.HolidayDays;
        g.Required = new WorkTotals(g.Input.Headcount * g.Input.HolidayDays);
        StrategySupport.Add(ctx, g, "holiday-premium", "Holiday premium", guardDays * perDay, guardDays, "days", perDay);
        StrategySupport.Settle(ctx, g);
    }
}
