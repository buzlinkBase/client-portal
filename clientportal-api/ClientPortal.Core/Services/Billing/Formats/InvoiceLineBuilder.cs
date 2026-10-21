using ClientPortal.Core.Services.Billing.Pricing;
using ClientPortal.Domain.Entities;

namespace ClientPortal.Core.Services.Billing.Formats;

public sealed record BuiltLine(InvoiceLineKind Kind, string Description, string GroupKey, decimal Quantity, decimal UnitRate, decimal Amount);

/// <summary>
/// Turns a priced result into invoice lines that add up to the amount before VAT: the computation lines of each group (or, for all-in
/// rates, the personnel amount taken out of them) and the group's agency fee. Manual adjustments are kept as their own lines, so only
/// their agency fee is added here.
/// </summary>
public static class InvoiceLineBuilder
{
    public const string AdjustmentPrefix = "adj:";

    public static IReadOnlyList<BuiltLine> Build(PricedResult result, bool inclusive)
    {
        var lines = new List<BuiltLine>();
        foreach (var g in result.Groups)
        {
            var isAdjustment = g.Key.StartsWith(AdjustmentPrefix, StringComparison.Ordinal);
            if (!isAdjustment)
            {
                if (inclusive)
                {
                    lines.Add(new BuiltLine(InvoiceLineKind.Contract, $"{g.Label}: amount for personnel", g.Key, g.Headcount, 0, g.Base));
                }
                else
                {
                    foreach (var l in g.Lines)
                        lines.Add(new BuiltLine(Kind(l), $"{g.Label}: {l.Label}", g.Key, Math.Round(l.Quantity ?? 1, 2), Math.Round(l.Rate ?? l.Amount, 4), l.Amount));
                }
            }
            if (g.AgencyFee != 0)
                lines.Add(new BuiltLine(InvoiceLineKind.AgencyFee, $"{g.Label}: agency fee", g.Key, 1, g.AgencyFee, g.AgencyFee));
        }
        return lines;
    }

    private static InvoiceLineKind Kind(PricedLine l) => l.Code switch
    {
        "contract" or "fixed" or "holiday-premium" => InvoiceLineKind.Contract,
        "days" or "hours" => InvoiceLineKind.Regular,
        "overtime" or "additional-overtime" => InvoiceLineKind.Overtime,
        "holiday-hours" => InvoiceLineKind.Holiday,
        "night-diff" => InvoiceLineKind.NightDiff,
        "less-regular" or "less-overtime" => InvoiceLineKind.Deduction,
        "add-less" => l.Amount < 0 ? InvoiceLineKind.Deduction : InvoiceLineKind.Regular,
        _ => InvoiceLineKind.Adjustment,
    };

    /// <summary>The invoice's money fields. The total is the priced gross; the amount before VAT is derived from it so they always agree.</summary>
    public static (decimal Subtotal, decimal Vat, decimal Total, decimal Withholding) Totals(PricedResult r) => (r.Gross - r.Vat, r.Vat, r.Gross, r.Withholding);
}
