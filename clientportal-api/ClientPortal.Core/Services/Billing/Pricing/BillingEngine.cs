using ClientPortal.Core.Abstractions;
using ClientPortal.Domain.Entities;

namespace ClientPortal.Core.Services.Billing.Pricing;

public interface IBillingEngine
{
    PricedResult Price(PricingRequest request);
}

/// <summary>
/// Prices a billing: the format's pricing strategy turns each group into computation lines, then the fee and tax chain adds the
/// agency fee, VAT and withholding. Pure (no database), so every client's format can be pinned by tests against its real billings.
/// </summary>
public sealed class BillingEngine : IBillingEngine
{
    private readonly IReadOnlyDictionary<PricingMethod, IPricingStrategy> _strategies;

    public BillingEngine(IEnumerable<IPricingStrategy> strategies)
    {
        _strategies = strategies.ToDictionary(s => s.Method);
    }

    public static BillingEngine Default { get; } = new(
    [
        new ContractDeductionStrategy(), new RequiredVsActualStrategy(), new DailyActualStrategy(),
        new HourlyActualStrategy(), new FixedStrategy(), new HolidayPremiumStrategy(),
    ]);

    public PricedResult Price(PricingRequest request)
    {
        var p = request.Params;
        if (p.CutoffsPerMonth < 1 || p.DaysPerMonth <= 0 || p.HoursPerDay <= 0 || p.RegularHoursPerDay < 0 || p.RegularHoursPerDay > p.HoursPerDay)
            throw new PortalException("The billing format has invalid days per month, hours per day or cutoffs per month.");
        if (request.Groups.Any(g => g.Headcount < 0))
            throw new PortalException("Headcount cannot be negative.");
        if (!_strategies.TryGetValue(p.Method, out var strategy))
            throw new PortalException($"The pricing method {p.Method} is not supported.");

        var groups = request.Groups.Select(g => new GroupWork(g)).ToList();
        var ctx = new PricingContext(p, request.Fees, groups);
        foreach (var group in groups)
        {
            if (group.Input.FixedAmount is { } amount)
            {
                // A manual adjustment: a personnel amount as entered, still subject to the agency fee and taxes.
                StrategySupport.Add(ctx, group, "adjustment", group.Input.Label, amount, 1, null, amount);
                group.Base = group.LinesTotal;
                continue;
            }
            strategy.Price(ctx, group);
        }
        ChargeChain.Build().Handle(ctx);

        return Result(ctx);
    }

    private static PricedResult Result(PricingContext ctx)
    {
        static decimal M(decimal v) => PricingContext.Money(v);

        var groups = ctx.Groups.Select(g =>
        {
            var gross = g.Base + g.AgencyFee + g.Vat;
            var lines = g.Lines.Select(l => new PricedLine(l.Code, l.Label, M(l.Amount), l.Quantity is { } q ? Math.Round(q, 4) : null, l.Unit,
                l.Rate is { } r ? Math.Round(r, 4) : null)).ToList();
            return new PricedGroup(g.Input.Key, g.Input.Label, g.Input.Headcount, Math.Round(g.HourlyRate, 4), g.Required, g.Actual, lines,
                M(g.Base), M(g.AgencyFee), M(g.Vat), M(gross), M(g.Withholding), M(gross - g.Withholding));
        }).ToList();

        var totalGross = ctx.TotalBase + ctx.TotalAgencyFee + ctx.TotalVat;
        var sales = ctx.Fees.VatBase switch
        {
            TaxBase.AgencyFee => new VatSales(M(ctx.TotalAgencyFee), M(ctx.TotalBase), 0, M(ctx.TotalVat)),
            TaxBase.Total => new VatSales(M(ctx.TotalBase + ctx.TotalAgencyFee), 0, 0, M(ctx.TotalVat)),
            _ => new VatSales(0, M(ctx.TotalBase + ctx.TotalAgencyFee), 0, 0),
        };
        return new PricedResult(groups, M(ctx.TotalBase), M(ctx.TotalAgencyFee), M(ctx.TotalVat), M(totalGross), M(ctx.TotalWithholding),
            M(totalGross - ctx.TotalWithholding), sales);
    }
}
