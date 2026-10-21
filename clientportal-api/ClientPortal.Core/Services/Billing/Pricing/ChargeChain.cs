using ClientPortal.Domain.Entities;

namespace ClientPortal.Core.Services.Billing.Pricing;

/// <summary>
/// One step of the fee and tax chain (Chain of Responsibility): rate decomposition, agency fee, VAT, withholding, totals.
/// Each step does its part and passes the context on, so a format's tax rules are composed rather than branched in one place.
/// </summary>
public abstract class ChargeHandler
{
    private ChargeHandler? _next;

    public ChargeHandler SetNext(ChargeHandler next)
    {
        _next = next;
        return next;
    }

    public void Handle(PricingContext ctx)
    {
        Apply(ctx);
        _next?.Handle(ctx);
    }

    protected abstract void Apply(PricingContext ctx);

    /// <summary>Per-day pricing whose fee and VAT are rounded per day before multiplying.</summary>
    protected static bool UsesUnitRates(PricingContext ctx, GroupWork g) =>
        ctx.Fees.Rounding == RoundingMode.RoundUnitRates && g.UnitQuantity > 0 && ctx.Fees.AgencyFeeMode == AgencyFeeMode.PercentOfBase;

    protected static decimal FixedFee(PricingContext ctx, GroupWork g)
    {
        var monthly = g.Input.Rate.AgencyFeeMonthly
                      ?? throw new InvalidOperationException($"'{g.Input.Label}' has no fixed agency fee per month, but the format bills a fixed agency fee.");
        return ctx.Step(g.Input.Headcount * monthly / Math.Max(1, ctx.Params.CutoffsPerMonth));
    }
}

/// <summary>Builds the standard chain in its fixed order.</summary>
public static class ChargeChain
{
    public static ChargeHandler Build()
    {
        var head = new DecompositionHandler();
        head.SetNext(new AgencyFeeHandler())
            .SetNext(new VatHandler())
            .SetNext(new WithholdingHandler())
            .SetNext(new TotalsHandler());
        return head;
    }
}

/// <summary>For all-in rates: takes the agency fee and VAT out of the amount, leaving the amount paid to personnel.</summary>
public sealed class DecompositionHandler : ChargeHandler
{
    protected override void Apply(PricingContext ctx)
    {
        var f = ctx.Fees;
        foreach (var g in ctx.Groups)
        {
            if (g.InclusiveAmount is not { } inclusive)
                continue;

            decimal fee;
            decimal vat;
            switch (f.AgencyFeeMode)
            {
                case AgencyFeeMode.FixedPerHeadMonthly:
                    fee = FixedFee(ctx, g);
                    vat = f.VatBase switch
                    {
                        TaxBase.AgencyFee => ctx.Step(fee * f.VatRate),
                        TaxBase.Total => ctx.Step(inclusive * f.VatRate / (1 + f.VatRate)),
                        _ => 0,
                    };
                    break;
                case AgencyFeeMode.PercentOfBase:
                    var personnel = f.VatBase switch
                    {
                        TaxBase.AgencyFee => inclusive / (1 + f.AgencyFeeRate * (1 + f.VatRate)),
                        TaxBase.Total => inclusive / ((1 + f.AgencyFeeRate) * (1 + f.VatRate)),
                        _ => inclusive / (1 + f.AgencyFeeRate),
                    };
                    fee = ctx.Step(personnel * f.AgencyFeeRate);
                    vat = f.VatBase switch
                    {
                        TaxBase.AgencyFee => ctx.Step(fee * f.VatRate),
                        TaxBase.Total => ctx.Step(inclusive * f.VatRate / (1 + f.VatRate)),
                        _ => 0,
                    };
                    break;
                default:
                    fee = 0;
                    vat = f.VatBase == TaxBase.Total ? ctx.Step(inclusive * f.VatRate / (1 + f.VatRate)) : 0;
                    break;
            }

            g.AgencyFee = fee;
            g.Vat = vat;
            g.Base = inclusive - fee - vat;
            g.FeesSet = true;
        }
    }
}

public sealed class AgencyFeeHandler : ChargeHandler
{
    protected override void Apply(PricingContext ctx)
    {
        var f = ctx.Fees;
        foreach (var g in ctx.Groups.Where(g => !g.FeesSet))
        {
            g.AgencyFee = f.AgencyFeeMode switch
            {
                AgencyFeeMode.PercentOfBase when UsesUnitRates(ctx, g) =>
                    g.UnitQuantity * PricingContext.Money(g.UnitBase * f.AgencyFeeRate) + ctx.Step((g.Base - g.UnitQuantity * g.UnitBase) * f.AgencyFeeRate),
                AgencyFeeMode.PercentOfBase => ctx.Step(g.Base * f.AgencyFeeRate),
                // A manual adjustment carries no headcount, so a fixed per-head fee does not apply to it.
                AgencyFeeMode.FixedPerHeadMonthly => g.Input.FixedAmount is null ? FixedFee(ctx, g) : 0,
                _ => 0,
            };
        }
    }
}

public sealed class VatHandler : ChargeHandler
{
    protected override void Apply(PricingContext ctx)
    {
        var f = ctx.Fees;
        foreach (var g in ctx.Groups.Where(g => !g.FeesSet))
        {
            g.Vat = f.VatBase switch
            {
                // Per-day VAT is taken from the unrounded per-day fee, then rounded, then multiplied by the days.
                TaxBase.AgencyFee when UsesUnitRates(ctx, g) =>
                    g.UnitQuantity * PricingContext.Money(g.UnitBase * f.AgencyFeeRate * f.VatRate)
                    + ctx.Step((g.Base - g.UnitQuantity * g.UnitBase) * f.AgencyFeeRate * f.VatRate),
                TaxBase.AgencyFee => ctx.Step(g.AgencyFee * f.VatRate),
                TaxBase.Total => ctx.Step((g.Base + g.AgencyFee) * f.VatRate),
                _ => 0,
            };
        }
    }
}

public sealed class WithholdingHandler : ChargeHandler
{
    protected override void Apply(PricingContext ctx)
    {
        var f = ctx.Fees;
        foreach (var g in ctx.Groups)
        {
            g.Withholding = f.WithholdingBase switch
            {
                TaxBase.AgencyFee => ctx.Step(g.AgencyFee * f.WithholdingRate),
                TaxBase.Total => ctx.Step((g.Base + g.AgencyFee) * f.WithholdingRate),
                _ => 0,
            };
        }
    }
}

/// <summary>
/// Invoice totals. In full precision the groups' unrounded figures are added up. When every step is rounded, the fee and taxes are
/// computed once on the rounded invoice totals, the way a billing summary is built.
/// </summary>
public sealed class TotalsHandler : ChargeHandler
{
    protected override void Apply(PricingContext ctx)
    {
        var f = ctx.Fees;
        ctx.TotalBase = ctx.Groups.Sum(g => g.Base);
        ctx.TotalAgencyFee = ctx.Groups.Sum(g => g.AgencyFee);
        ctx.TotalVat = ctx.Groups.Sum(g => g.Vat);
        ctx.TotalWithholding = ctx.Groups.Sum(g => g.Withholding);

        if (f.Rounding != RoundingMode.RoundEachStep)
            return;

        ctx.TotalBase = PricingContext.Money(ctx.TotalBase);
        if (f.AgencyFeeMode == AgencyFeeMode.PercentOfBase && !ctx.Groups.Any(g => g.FeesSet))
            ctx.TotalAgencyFee = PricingContext.Money(ctx.TotalBase * f.AgencyFeeRate);
        ctx.TotalVat = f.VatBase switch
        {
            TaxBase.AgencyFee => PricingContext.Money(ctx.TotalAgencyFee * f.VatRate),
            TaxBase.Total => PricingContext.Money((ctx.TotalBase + ctx.TotalAgencyFee) * f.VatRate),
            _ => 0,
        };
        ctx.TotalWithholding = f.WithholdingBase switch
        {
            TaxBase.AgencyFee => PricingContext.Money(ctx.TotalAgencyFee * f.WithholdingRate),
            TaxBase.Total => PricingContext.Money((ctx.TotalBase + ctx.TotalAgencyFee) * f.WithholdingRate),
            _ => 0,
        };
    }
}
