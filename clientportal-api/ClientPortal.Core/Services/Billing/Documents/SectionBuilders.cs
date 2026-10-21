using ClientPortal.Core.Services.Billing.Formats;
using ClientPortal.Core.Services.Billing.Pricing;
using ClientPortal.Domain.Entities;
using static ClientPortal.Core.Services.Billing.Documents.SectionContext;

namespace ClientPortal.Core.Services.Billing.Documents;

/// <summary>Lays out one section type of a billing packet (Strategy pattern, one per section type in <see cref="SectionTypes"/>).</summary>
public interface ISectionBuilder
{
    string Type { get; }
    DocumentSection Build(SectionContext ctx, SectionConfig config);
}

public static class SectionBuilders
{
    public static IReadOnlyDictionary<string, ISectionBuilder> All { get; } = new ISectionBuilder[]
    {
        new CoverSummaryBuilder(), new StatementOfAccountBuilder(), new AttendanceSummaryBuilder(), new PayrollSummaryBuilder(), new DtrGridBuilder(),
        new WorkSummaryBuilder(), new TimesheetBuilder(), new DetachmentCalendarBuilder(), new AugmentationSheetBuilder(), new UploadedAnnexesBuilder(),
    }.ToDictionary(b => b.Type);

    internal static string Title(SectionConfig config, string fallback) => string.IsNullOrWhiteSpace(config.Title) ? fallback : config.Title;

    internal static bool Option(SectionConfig config, string key, bool fallback) =>
        config.Options is not null && config.Options.TryGetValue(key, out var v) ? string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) : fallback;

    internal static IReadOnlyList<string> Columns(SectionConfig config, string type) =>
        config.Columns is { Count: > 0 } ? config.Columns : SectionTypes.Find(type)!.DefaultColumns;

    /// <summary>
    /// The hours an employee-hours column shows. Overtime is split by the day it was worked on so no hour shows twice: "OT regular" is
    /// ordinary overtime, "SP hol OT" the special-holiday part, and "Legal" holds legal-holiday hours with their overtime. "OT Sunday" shows
    /// rest-day hours. Columns with nothing behind them (add OT comes from the arrangement, not the logs) show zero.
    /// </summary>
    internal static decimal Hours(string key, GuardTotals t) => key switch
    {
        "regularHours" => t.Regular,
        "overtime" => t.OrdinaryOvertime,
        "sundayOvertime" => t.RestDay,
        "specialHoliday" => t.SpecialHoliday,
        "specialHolidayOvertime" => t.SpecialHolidayOvertime,
        "legalHoliday" => t.LegalHoliday + t.LegalHolidayOvertime,
        "paidLeave" => t.PaidLeave,
        "nightDiff" => t.NightDiff,
        _ => 0,
    };

    internal static List<DocumentBlock> WithSignatures(SectionContext ctx, string type, params DocumentBlock?[] blocks)
    {
        var list = blocks.Where(b => b is not null).Select(b => b!).ToList();
        if (ctx.Signatures(type) is { } signatures)
            list.Add(signatures);
        return list;
    }
}

/// <summary>The billing summary: one line per group, then fee, VAT and withholding; optionally the cost summary and the VAT-sales block.</summary>
public sealed class CoverSummaryBuilder : ISectionBuilder
{
    public string Type => SectionTypes.CoverSummary;

    public DocumentSection Build(SectionContext ctx, SectionConfig config)
    {
        var r = ctx.Result;
        var catalogue = SectionTypes.Find(Type)!.Columns.ToDictionary(c => c.Key, c => c.Label);
        var keys = SectionBuilders.Columns(config, Type);
        var columns = keys.Select(k => new TableColumn(k, k switch
        {
            "headcount" => $"No. of {ctx.Term("guards")}",
            "rate" => $"Rate/{ctx.Term("SG")}/month",
            "area" => "Area assigned",
            _ => catalogue[k],
        }, k is "area" or "reference" ? ColumnAlign.Center : ColumnAlign.Right)).ToList();

        var rows = r.Groups.Where(g => !g.Key.StartsWith(InvoiceLineBuilder.AdjustmentPrefix, StringComparison.Ordinal)).Select(g =>
        {
            var snap = ctx.Group(g.Key);
            return (IReadOnlyList<TableCell>)keys.Select(k => k switch
            {
                "area" => Text(g.Label),
                "reference" => Text(ctx.Header.InvoiceNumber ?? string.Empty),
                "headcount" => Count(g.Headcount),
                "hours" => Number(g.Actual.RegularHours + g.Actual.OvertimeHours),
                "rate" => snap is null ? TableCell.Empty : Money(ctx.MonthlyDisplayRate(snap)),
                "total" => Money(g.Net),
                _ => TableCell.Empty,
            }).ToList();
        }).ToList();
        var footer = keys.Select((k, i) => i == 0 ? Text("Total amount due", true) : k == "total" ? Money(r.Net, true) : TableCell.Empty).ToList();

        var fees = ctx.Format.Fees;
        var amounts = new List<AmountLine> { new($"Total amount to {ctx.Term("guards")} and other components", r.Base) };
        foreach (var g in r.Groups.Where(g => g.AgencyFee != 0))
            amounts.Add(new AmountLine($"Add: agency fee - {g.Label}", g.AgencyFee));
        if (fees.VatBase != TaxBase.None)
            amounts.Add(new AmountLine($"{Percent(fees.VatRate)} VAT{(fees.VatBase == TaxBase.AgencyFee ? " (AF)" : string.Empty)}", r.Vat));
        amounts.Add(new AmountLine("Gross billing amount", r.Gross, Emphasis: AmountEmphasis.Subtotal));
        if (r.Withholding != 0)
            amounts.Add(new AmountLine($"Less: withholding tax ({Percent(fees.WithholdingRate)}{(fees.WithholdingBase == TaxBase.AgencyFee ? " of AF" : string.Empty)})", -r.Withholding));
        amounts.Add(new AmountLine("TOTAL AMOUNT DUE", r.Net, Emphasis: AmountEmphasis.Total));

        var blocks = new List<DocumentBlock?>
        {
            ctx.HeaderFields(),
            new TableBlock(null, columns, rows, [footer]),
            new AmountsBlock("Summary", amounts),
            SectionBuilders.Option(config, "costSummary", false) ? CostSummary(ctx) : null,
            SectionBuilders.Option(config, "vatSales", true) ? VatSales(ctx) : null,
        };
        return new DocumentSection(Type, SectionBuilders.Title(config, ctx.Format.Title), config.Landscape,
            [new DocumentPage(null, SectionBuilders.WithSignatures(ctx, Type, [.. blocks]))]);
    }

    /// <summary>Total contract cost per cutoff at the all-in rate, less the hours not rendered expressed as vacant post-days.</summary>
    private static AmountsBlock? CostSummary(SectionContext ctx)
    {
        var p = ctx.Params;
        var groups = ctx.Result.Groups.Select(g => (Priced: g, Snap: ctx.Group(g.Key))).Where(x => x.Snap is { Basis: RateBasis.MonthlyPerHead }).ToList();
        if (groups.Count == 0)
            return null;

        var monthly = groups.Sum(x => x.Priced.Headcount * ctx.MonthlyDisplayRate(x.Snap!));
        var lines = new List<AmountLine>
        {
            new("Total contract monthly cost", monthly),
            new($"Per cutoff (1/{p.CutoffsPerMonth})", monthly / p.CutoffsPerMonth, Emphasis: AmountEmphasis.Subtotal),
        };
        foreach (var (priced, snap) in groups)
        {
            var lessPersonnel = -priced.Lines.Where(l => l.Code.StartsWith("less-", StringComparison.Ordinal) || l.Code == "add-less").Sum(l => l.Amount);
            if (lessPersonnel == 0)
                continue;
            var days = lessPersonnel / (snap!.Amount / p.DaysPerMonth);
            lines.Add(new AmountLine($"Less/add: vacant post-days - {priced.Label}", -days * ctx.MonthlyDisplayRate(snap) / p.DaysPerMonth, Math.Round(days, 2), "days"));
        }
        lines.Add(new AmountLine("Gross billing amount", ctx.Result.Gross, Emphasis: AmountEmphasis.Subtotal));
        lines.Add(new AmountLine("Less: withholding tax", -ctx.Result.Withholding));
        lines.Add(new AmountLine("Total amount due", ctx.Result.Net, Emphasis: AmountEmphasis.Total));
        return new AmountsBlock("Cost summary", lines);
    }

    private static FieldsBlock VatSales(SectionContext ctx)
    {
        var s = ctx.Result.Sales;
        return new FieldsBlock(
        [
            new Field("VATable sales", FormatMoney(s.Vatable)), new Field("VAT-exempt sales", FormatMoney(s.Exempt)), new Field("Zero-rated sales", FormatMoney(s.ZeroRated)),
            new Field("VAT", FormatMoney(s.Vat)), new Field($"{Percent(ctx.Format.Fees.WithholdingRate)} withholding tax", FormatMoney(-ctx.Result.Withholding)),
        ]);
    }
}

/// <summary>One page per group: contract figures, the computation, and the employee hours table.</summary>
public sealed class StatementOfAccountBuilder : ISectionBuilder
{
    public string Type => SectionTypes.StatementOfAccount;

    public DocumentSection Build(SectionContext ctx, SectionConfig config)
    {
        var keys = SectionBuilders.Columns(config, Type);
        var catalogue = SectionTypes.Find(Type)!.Columns.ToDictionary(c => c.Key, c => c.Label);
        var overtimeKeys = new HashSet<string> { "overtime", "additionalOvertime", "sundayOvertime", "specialHoliday", "specialHolidayOvertime", "legalHoliday" };
        var columns = keys.Select(k => new TableColumn(k, k == "name" ? "Names" : catalogue[k], k == "name" ? ColumnAlign.Left : ColumnAlign.Right,
            overtimeKeys.Contains(k) ? "Overtime hours" : null)).ToList();

        var pages = new List<DocumentPage>();
        foreach (var g in ctx.Result.Groups.Where(g => !g.Key.StartsWith(InvoiceLineBuilder.AdjustmentPrefix, StringComparison.Ordinal)))
        {
            var snap = ctx.Group(g.Key);
            var extra = new List<Field> { new("Shift / line", g.Label), new($"No. of {ctx.Term("guards")} deployed", Count(g.Headcount).Text) };
            if (snap is not null)
            {
                extra.Add(new Field("Contract rate per month", FormatMoney(ctx.MonthlyDisplayRate(snap))));
                extra.Add(new Field("Daily rate", FormatMoney(ctx.DailyRate(snap))));
            }
            if (g.Required.RegularHours > 0)
            {
                extra.Add(new Field("Total no. hrs required", Number(g.Required.RegularHours).Text));
                extra.Add(new Field("Total no. days required", Number(g.Required.Days).Text));
                if (g.Required.OvertimeHours > 0)
                    extra.Add(new Field("Total no. OT required", Number(g.Required.OvertimeHours).Text));
            }

            var amounts = g.Lines.Select(l => new AmountLine(l.Label, l.Amount, l.Quantity, l.Unit, l.Rate)).ToList();
            var inclusive = ctx.Params.Inclusive;
            amounts.Add(new AmountLine("Gross billing", inclusive ? g.Gross : g.Base, Emphasis: AmountEmphasis.Subtotal));
            if (!inclusive)
            {
                if (g.AgencyFee != 0) amounts.Add(new AmountLine("Agency fee", g.AgencyFee));
                if (g.Vat != 0) amounts.Add(new AmountLine("VAT", g.Vat));
            }
            if (g.Withholding != 0)
            {
                var basis = ctx.Format.Fees.WithholdingBase == TaxBase.AgencyFee ? $" (AF {FormatMoney(g.AgencyFee)})" : string.Empty;
                amounts.Add(new AmountLine($"Less: {Percent(ctx.Format.Fees.WithholdingRate)} withholding tax{basis}", -g.Withholding));
            }
            amounts.Add(new AmountLine("Net total billing", g.Net, Emphasis: AmountEmphasis.Total));

            var guards = ctx.Guards(ctx.RowsOf(g.Key));
            var rows = guards.Select(t => (IReadOnlyList<TableCell>)keys.Select(k => Cell(ctx, k, t)).ToList()).ToList();
            rows.AddRange(Filler(config.FillerRows, keys.Count));
            var footer = keys.Select((k, i) => i == 0 ? Text("Total", true) : Total(ctx, k, guards)).ToList();

            pages.Add(new DocumentPage(g.Label, SectionBuilders.WithSignatures(ctx, Type,
                ctx.HeaderFields([.. extra]), new AmountsBlock(null, amounts), new TableBlock(null, columns, rows, [footer], Compact: true))));
        }
        return new DocumentSection(Type, SectionBuilders.Title(config, "STATEMENT OF ACCOUNT"), config.Landscape, pages);
    }

    internal static TableCell Cell(SectionContext ctx, string key, GuardTotals t) => key switch
    {
        "name" => Text(t.Name),
        "regularDays" => Number(ctx.Days(t.Regular)),
        _ => Number(SectionBuilders.Hours(key, t)),
    };

    private static TableCell Total(SectionContext ctx, string key, IReadOnlyList<GuardTotals> guards) => key switch
    {
        "regularDays" => Number(ctx.Days(guards.Sum(t => t.Regular)), true),
        _ => Number(guards.Sum(t => SectionBuilders.Hours(key, t)), true),
    };
}

/// <summary>Per group, per employee: all-in rate per day x days, with holiday and overtime amounts (the daily-rate clients' attachment).</summary>
public sealed class AttendanceSummaryBuilder : ISectionBuilder
{
    public string Type => SectionTypes.AttendanceSummary;

    public DocumentSection Build(SectionContext ctx, SectionConfig config)
    {
        var keys = SectionBuilders.Columns(config, Type);
        var catalogue = SectionTypes.Find(Type)!.Columns.ToDictionary(c => c.Key, c => c.Label);
        var columns = keys.Select(k => new TableColumn(k, catalogue[k], k == "name" ? ColumnAlign.Left : ColumnAlign.Right,
            k.StartsWith("holiday", StringComparison.Ordinal) ? "Holiday" : k.StartsWith("overtime", StringComparison.Ordinal) ? "Overtime" : null)).ToList();
        var p = ctx.Params;

        var pages = new List<DocumentPage>();
        foreach (var g in ctx.Result.Groups.Where(g => ctx.Group(g.Key) is not null))
        {
            var snap = ctx.Group(g.Key)!;
            // The all-in rate: personnel rate grossed up by the fee and VAT the group was actually billed.
            var allIn = g.Base > 0 ? g.Gross / g.Base : 1;
            var perDay = ctx.DailyRate(snap) * allIn;
            var perHour = p.HoursPerDay > 0 ? perDay / p.HoursPerDay : 0;

            var guards = ctx.Guards(ctx.RowsOf(g.Key));
            var rows = new List<IReadOnlyList<TableCell>>();
            decimal total = 0, days = 0, holidayAmount = 0, overtimeAmount = 0;
            foreach (var t in guards)
            {
                var d = ctx.Days(t.Regular);
                var amount = d * perDay;
                var hol = t.Holiday * perHour * p.HolidayMultiplier;
                var ot = t.Overtime * perHour * p.OvertimeMultiplier;
                days += d;
                holidayAmount += hol;
                overtimeAmount += ot;
                total += amount + hol + ot;
                rows.Add(keys.Select(k => k switch
                {
                    "name" => Text(t.Name),
                    "ratePerDay" => Money(perDay),
                    "days" => Number(d),
                    "amount" => Money(amount),
                    "holidayRate" or "overtimeRate" => Money(perHour),
                    "holidayHours" => Number(t.Holiday),
                    "holidayAmount" => Money(hol),
                    "overtimeHours" => Number(t.Overtime),
                    "overtimeAmount" => Money(ot),
                    "total" => Money(amount + hol + ot),
                    _ => TableCell.Empty,
                }).ToList());
            }
            rows.AddRange(Filler(config.FillerRows, keys.Count));
            var footer = keys.Select((k, i) => i == 0 ? Text("Gross total", true) : k switch
            {
                "days" => Number(days, true),
                "amount" => Money(days * perDay, true),
                "holidayHours" => Number(guards.Sum(x => x.Holiday), true),
                "holidayAmount" => Money(holidayAmount, true),
                "overtimeHours" => Number(guards.Sum(x => x.Overtime), true),
                "overtimeAmount" => Money(overtimeAmount, true),
                "total" => Money(total, true),
                _ => TableCell.Empty,
            }).ToList();

            var amounts = new AmountsBlock(null,
            [
                new AmountLine("Less: withholding tax on AF", -g.Withholding),
                new AmountLine("Grand total", g.Net, Emphasis: AmountEmphasis.Total),
            ]);
            pages.Add(new DocumentPage(g.Label, SectionBuilders.WithSignatures(ctx, Type,
                new FieldsBlock([new Field("Shift / line", g.Label), new Field("Period covered", ctx.Period()), new Field("Date", Date(ctx.Header.InvoiceDate))], 3),
                new TableBlock(null, columns, rows, [footer], Compact: true), amounts)));
        }
        return new DocumentSection(Type, SectionBuilders.Title(config, "ATTENDANCE SUMMARY"), config.Landscape, pages);
    }
}

/// <summary>Per employee, hours only: billing daily rate, paid leave/holiday, regular, overtime by day type, night differential.</summary>
public sealed class PayrollSummaryBuilder : ISectionBuilder
{
    public string Type => SectionTypes.PayrollSummaryHours;

    public DocumentSection Build(SectionContext ctx, SectionConfig config)
    {
        var keys = SectionBuilders.Columns(config, Type);
        var catalogue = SectionTypes.Find(Type)!.Columns.ToDictionary(c => c.Key, c => c.Label);
        var columns = keys.Select(k => new TableColumn(k, catalogue[k], k == "name" ? ColumnAlign.Left : ColumnAlign.Right,
            k is "overtime" or "specialHoliday" or "legalHoliday" ? "Overtime hours" : null)).ToList();

        var guards = ctx.Guards(ctx.Rows);
        var rateByGuard = ctx.Rows.GroupBy(r => r.GuardCode)
            .ToDictionary(g => g.Key, g => ctx.Group(g.First().GroupKey) is { } s ? ctx.DailyRate(s) : 0);
        var rows = guards.Select(t => (IReadOnlyList<TableCell>)keys.Select(k => k switch
        {
            "name" => Text(t.Name),
            "equivalentDailyRate" => Money(rateByGuard.GetValueOrDefault(t.Code)),
            _ => Number(SectionBuilders.Hours(k, t)),
        }).ToList()).ToList();
        rows.AddRange(Filler(config.FillerRows, keys.Count));

        decimal Sum(string k) => guards.Sum(t => SectionBuilders.Hours(k, t));
        var footer = new List<IReadOnlyList<TableCell>>
        {
            keys.Select((k, i) => i == 0 ? Text("Total hours", true) : k is "equivalentDailyRate" ? TableCell.Empty : Number(Sum(k), true)).ToList(),
        };
        if (SectionBuilders.Option(config, "totalsInDays", true))
            footer.Add(keys.Select((k, i) => i == 0 ? Text("Total days", true) : k is "equivalentDailyRate" ? TableCell.Empty : Number(ctx.Days(Sum(k)), true)).ToList());

        return new DocumentSection(Type, SectionBuilders.Title(config, "PAYROLL SUMMARY"), config.Landscape,
        [
            new DocumentPage(null, SectionBuilders.WithSignatures(ctx, Type,
                new FieldsBlock([new Field("Client", ctx.Header.ClientName), new Field("Period covered", ctx.Period())], 2),
                new TableBlock(null, columns, rows, footer, Compact: true))),
        ]);
    }
}

/// <summary>Employees x days (split day/night shift), with totals, manning per day and a summary.</summary>
public sealed class DtrGridBuilder : ISectionBuilder
{
    public string Type => SectionTypes.DtrGrid;

    public DocumentSection Build(SectionContext ctx, SectionConfig config)
    {
        var split = SectionBuilders.Option(config, "splitShifts", true);
        var showLate = SectionBuilders.Option(config, "showLate", true);
        var signature = SectionBuilders.Option(config, "signatureColumn", true);
        var dates = ctx.Dates();
        var guards = ctx.Guards(ctx.Rows);

        var columns = new List<TableColumn> { new("no", "No.", ColumnAlign.Center), new("name", "Name") };
        foreach (var d in dates)
        {
            if (split)
            {
                columns.Add(new TableColumn($"{d:yyyyMMdd}-ds", "DS", ColumnAlign.Center, DayLabel(d)));
                columns.Add(new TableColumn($"{d:yyyyMMdd}-ns", "NS", ColumnAlign.Center, DayLabel(d)));
            }
            else
            {
                columns.Add(new TableColumn($"{d:yyyyMMdd}", DayLabel(d), ColumnAlign.Center));
            }
        }
        columns.AddRange([new("ds", "Day shift", ColumnAlign.Right, "Total"), new("ns", "Night shift", ColumnAlign.Right, "Total"),
            new("regular", "Regular hrs", ColumnAlign.Right, "Total"), new("overtime", "OT hrs", ColumnAlign.Right, "Total")]);
        if (showLate)
            columns.AddRange([new("lateDs", "Late DS", ColumnAlign.Right, "Total"), new("lateNs", "Late NS", ColumnAlign.Right, "Total")]);
        columns.Add(new TableColumn("duty", "Duty hrs", ColumnAlign.Right, "Total"));
        if (signature)
            columns.Add(new TableColumn("signature", "Employee signature"));

        var rows = new List<IReadOnlyList<TableCell>>();
        var no = 1;
        foreach (var t in guards)
        {
            var cells = new List<TableCell> { Count(no++), Text(t.Name) };
            foreach (var d in dates)
            {
                var day = t.Rows.Where(r => r.Date == d).ToList();
                if (split)
                {
                    cells.Add(Number(day.Where(r => !IsNight(r)).Sum(r => r.Regular + r.Overtime + r.Holiday), blankZero: true));
                    cells.Add(Number(day.Where(IsNight).Sum(r => r.Regular + r.Overtime + r.Holiday), blankZero: true));
                }
                else
                {
                    cells.Add(Number(day.Sum(r => r.Regular + r.Overtime + r.Holiday), blankZero: true));
                }
            }
            cells.AddRange([Count(t.DayShifts), Count(t.NightShifts), Number(t.Regular), Number(t.Overtime)]);
            if (showLate)
                cells.AddRange([Number(t.LateDay), Number(t.LateNight)]);
            cells.Add(Number(t.Hours));
            if (signature)
                cells.Add(TableCell.Empty);
            rows.Add(cells);
        }

        var hoursPerColumn = new List<TableCell> { TableCell.Empty, Text("Total hrs/shift/day", true) };
        var manning = new List<TableCell> { TableCell.Empty, Text("Total manning/day", true) };
        foreach (var d in dates)
        {
            var day = ctx.Rows.Where(r => r.Date == d && r.Worked).ToList();
            if (split)
            {
                hoursPerColumn.Add(Number(day.Where(r => !IsNight(r)).Sum(r => r.Regular + r.Overtime + r.Holiday), true, true));
                hoursPerColumn.Add(Number(day.Where(IsNight).Sum(r => r.Regular + r.Overtime + r.Holiday), true, true));
                manning.Add(Count(day.Where(r => !IsNight(r)).Select(r => r.GuardCode).Distinct().Count(), true));
                manning.Add(Count(day.Where(IsNight).Select(r => r.GuardCode).Distinct().Count(), true));
            }
            else
            {
                hoursPerColumn.Add(Number(day.Sum(r => r.Regular + r.Overtime + r.Holiday), true, true));
                manning.Add(Count(day.Select(r => r.GuardCode).Distinct().Count(), true));
            }
        }
        var tail = columns.Count - hoursPerColumn.Count;
        hoursPerColumn.AddRange([Count(guards.Sum(t => t.DayShifts), true), Count(guards.Sum(t => t.NightShifts), true), Number(guards.Sum(t => t.Regular), true),
            Number(guards.Sum(t => t.Overtime), true)]);
        if (showLate)
            hoursPerColumn.AddRange([Number(guards.Sum(t => t.LateDay), true), Number(guards.Sum(t => t.LateNight), true)]);
        hoursPerColumn.Add(Number(guards.Sum(t => t.Hours), true));
        if (signature)
            hoursPerColumn.Add(TableCell.Empty);
        manning.AddRange(Enumerable.Repeat(TableCell.Empty, tail));

        var dayRows = ctx.Rows.Where(r => !IsNight(r)).ToList();
        var nightRows = ctx.Rows.Where(IsNight).ToList();
        var summary = new FieldsBlock(
        [
            new Field("Total day shift - reg hrs / OT hrs / late hrs",
                $"{Number(dayRows.Sum(r => r.Regular)).Text} / {Number(dayRows.Sum(r => r.Overtime)).Text} / {Number(dayRows.Sum(r => r.LateMinutes) / 60m).Text}"),
            new Field("Total night shift - reg hrs / OT hrs / late hrs",
                $"{Number(nightRows.Sum(r => r.Regular)).Text} / {Number(nightRows.Sum(r => r.Overtime)).Text} / {Number(nightRows.Sum(r => r.LateMinutes) / 60m).Text}"),
            new Field("Total days", Number(ctx.Days(ctx.Rows.Sum(r => r.Regular))).Text),
        ]);

        return new DocumentSection(Type, SectionBuilders.Title(config, "DAILY TIME RECORD SUMMARY"), config.Landscape,
        [
            new DocumentPage(null, SectionBuilders.WithSignatures(ctx, Type,
                new FieldsBlock([new Field("Detachment", ctx.Header.ScopeLabel is { } s ? $"{ctx.Header.ClientName} - {s}" : ctx.Header.ClientName), new Field("Date covered", ctx.Period())], 2),
                new TableBlock(null, columns, rows, [hoursPerColumn, manning], Compact: true),
                new NoteBlock("Legend: DS = day shift, NS = night shift. Figures are hours rendered."), summary)),
        ]);
    }
}

/// <summary>Per employee: day-shift and night-shift hours and days, holiday hours and totals.</summary>
public sealed class WorkSummaryBuilder : ISectionBuilder
{
    public string Type => SectionTypes.WorkSummaryByDayType;

    public DocumentSection Build(SectionContext ctx, SectionConfig config)
    {
        var columns = new List<TableColumn>
        {
            new("no", "No.", ColumnAlign.Center), new("name", "Name"),
            new("dsReg", "Reg hrs", ColumnAlign.Right, "Regular day - day shift"), new("dsDays", "Reg days", ColumnAlign.Right, "Regular day - day shift"),
            new("dsOt", "OT hrs", ColumnAlign.Right, "Regular day - day shift"),
            new("nsReg", "Reg hrs", ColumnAlign.Right, "Regular day - night shift"), new("nsDays", "Reg days", ColumnAlign.Right, "Regular day - night shift"),
            new("nsOt", "OT hrs", ColumnAlign.Right, "Regular day - night shift"),
            new("legal", "Legal hrs", ColumnAlign.Right, "Holiday"), new("special", "Special hrs", ColumnAlign.Right, "Holiday"),
            new("basic", "Total basic hrs", ColumnAlign.Right, "Total"), new("ot", "Total OT", ColumnAlign.Right, "Total"), new("hours", "Total hours", ColumnAlign.Right, "Total"),
            new("days", "Total days", ColumnAlign.Right, "Total"),
        };

        var guards = ctx.Guards(ctx.Rows);
        IReadOnlyList<TableCell> Line(IReadOnlyList<AttendanceSnapshotRow> rows, TableCell no, TableCell name, bool bold)
        {
            var day = rows.Where(r => !IsNight(r)).ToList();
            var night = rows.Where(IsNight).ToList();
            var basic = rows.Sum(r => r.Regular);
            return
            [
                no, name, Number(day.Sum(r => r.Regular), bold), Number(ctx.Days(day.Sum(r => r.Regular)), bold), Number(day.Sum(r => r.Overtime), bold),
                Number(night.Sum(r => r.Regular), bold), Number(ctx.Days(night.Sum(r => r.Regular)), bold), Number(night.Sum(r => r.Overtime), bold),
                Number(rows.Sum(r => r.LegalHolidayHours), bold), Number(rows.Sum(r => r.SpecialHolidayHours), bold), Number(basic, bold), Number(rows.Sum(r => r.Overtime), bold),
                Number(rows.Sum(r => r.Regular + r.Overtime + r.Holiday), bold), Number(ctx.Days(basic), bold),
            ];
        }

        var no = 1;
        var rows = guards.Select(t => Line(t.Rows, Count(no++), Text(t.Name), false)).ToList();
        var footer = Line(ctx.Rows, TableCell.Empty, Text("Total", true), true);
        return new DocumentSection(Type, SectionBuilders.Title(config, "WORK SUMMARY"), config.Landscape,
        [
            new DocumentPage(null, SectionBuilders.WithSignatures(ctx, Type,
                new FieldsBlock([new Field("Client", ctx.Header.ClientName), new Field("For payroll period", ctx.Period())], 2),
                new TableBlock(null, columns, rows, [footer], Compact: true))),
        ]);
    }
}

/// <summary>Raw time-in and time-out per employee per day, with a verification box.</summary>
public sealed class TimesheetBuilder : ISectionBuilder
{
    public string Type => SectionTypes.Timesheet;

    public DocumentSection Build(SectionContext ctx, SectionConfig config)
    {
        var columns = new List<TableColumn> { new("date", "Date"), new("in", "In", ColumnAlign.Center), new("out", "Out", ColumnAlign.Center), new("hours", "Hours", ColumnAlign.Right) };
        var pages = ctx.Guards(ctx.Rows).Select(t =>
        {
            var rows = t.Rows.OrderBy(r => r.Date).ThenBy(r => r.TimeIn).Select(r =>
            {
                if (!r.Worked)
                    return (IReadOnlyList<TableCell>)[Text(r.Date.ToString("MM/dd/yyyy")), Text(r.DayOffCode), TableCell.Empty, TableCell.Empty];
                var inAt = r.Punches.Where(p => p.Kind == "in").Select(p => (DateTime?)p.At).Min() ?? r.TimeIn;
                var outAt = r.Punches.Where(p => p.Kind == "out").Select(p => (DateTime?)p.At).Max() ?? r.TimeOut;
                return (IReadOnlyList<TableCell>)[Text(r.Date.ToString("MM/dd/yyyy")), Text(inAt?.ToString("h:mm tt") ?? string.Empty),
                    Text(outAt?.ToString("h:mm tt") ?? string.Empty), Number(r.Regular + r.Overtime + r.Holiday)];
            }).ToList();
            var blocks = new List<DocumentBlock>
            {
                new FieldsBlock([new Field("Employee", $"{t.Name} ({t.Code})"), new Field("Period", ctx.Period())], 2),
                new TableBlock(null, columns, rows, [[Text("Total", true), TableCell.Empty, TableCell.Empty, Number(t.Hours, true)]], Compact: true),
            };
            if (SectionBuilders.Option(config, "verificationBox", true) && ctx.Signatures(Type) is { } verify)
                blocks.Add(verify);
            return new DocumentPage(t.Name, blocks);
        }).ToList();
        return new DocumentSection(Type, SectionBuilders.Title(config, "TIMESHEET REPORT"), config.Landscape, pages);
    }
}

/// <summary>A calendar per employee: hours per day, totals of days, nights, regular and overtime hours.</summary>
public sealed class DetachmentCalendarBuilder : ISectionBuilder
{
    public string Type => SectionTypes.DetachmentCalendar;

    public DocumentSection Build(SectionContext ctx, SectionConfig config)
    {
        var dates = ctx.Dates();
        var columns = new List<TableColumn> { new("no", "No.", ColumnAlign.Center), new("name", "Name") };
        columns.AddRange(dates.Select(d => new TableColumn($"{d:yyyyMMdd}", DayLabel(d), ColumnAlign.Center, Weekday(d))));
        columns.AddRange([new("days", "No. of days", ColumnAlign.Right), new("nights", "No. of nights", ColumnAlign.Right), new("totalDays", "Total days", ColumnAlign.Right),
            new("regular", "Reg. hours", ColumnAlign.Right), new("overtime", "Overtime", ColumnAlign.Right), new("total", "Total hours", ColumnAlign.Right),
            new("signature", "Signature")]);

        var guards = ctx.Guards(ctx.Rows);
        var no = 1;
        var rows = guards.Select(t =>
        {
            var cells = new List<TableCell> { Count(no++), Text(t.Name) };
            foreach (var d in dates)
            {
                var day = t.Rows.Where(r => r.Date == d).ToList();
                var hours = day.Sum(r => r.Regular + r.Overtime + r.Holiday);
                // A day without work is shaded, as on the paper form, with its code when the source says why (AB, VL, SL, LV, DO).
                var code = day.Select(r => r.DayOffCode).FirstOrDefault(c => c.Length > 0) ?? string.Empty;
                cells.Add(hours == 0 ? new TableCell(code, Shade: true) : Number(hours));
            }
            cells.AddRange([Count(t.DayShifts), Count(t.NightShifts), Count(t.DayShifts + t.NightShifts), Number(t.Regular), Number(t.Overtime), Number(t.Hours), TableCell.Empty]);
            return (IReadOnlyList<TableCell>)cells;
        }).ToList();
        var footer = new List<TableCell> { TableCell.Empty, Text("Total", true) };
        footer.AddRange(dates.Select(_ => TableCell.Empty));
        footer.AddRange([Count(guards.Sum(t => t.DayShifts), true), Count(guards.Sum(t => t.NightShifts), true), Count(guards.Sum(t => t.DayShifts + t.NightShifts), true),
            Number(guards.Sum(t => t.Regular), true), Number(guards.Sum(t => t.Overtime), true), Number(guards.Sum(t => t.Hours), true), TableCell.Empty]);

        return new DocumentSection(Type, SectionBuilders.Title(config, "DETACHMENT DTR"), config.Landscape,
        [
            new DocumentPage(null, SectionBuilders.WithSignatures(ctx, Type,
                new FieldsBlock([new Field("Detachment", ctx.Header.ClientName), new Field("Covered period", ctx.Period())], 2),
                new TableBlock(null, columns, rows, [footer], Compact: true),
                new NoteBlock("Shaded days have no work: AB = absent, VL = vacation leave, SL = sick leave, LV = other leave, DO = day off; blank = no time log."))),
        ]);
    }
}

/// <summary>Augmentation hours per guard per day, with time of duty and where they served.</summary>
public sealed class AugmentationSheetBuilder : ISectionBuilder
{
    public string Type => SectionTypes.AugmentationSheet;

    public DocumentSection Build(SectionContext ctx, SectionConfig config)
    {
        var dates = ctx.Dates();
        var columns = new List<TableColumn> { new("no", "No.", ColumnAlign.Center), new("name", "Name") };
        columns.AddRange(dates.Select(d => new TableColumn($"{d:yyyyMMdd}", DayLabel(d), ColumnAlign.Center, Weekday(d))));
        columns.AddRange([new("total", "Total hours", ColumnAlign.Right), new("basic", "Basic hours", ColumnAlign.Right), new("ot", "OT hours", ColumnAlign.Right),
            new("nd", "Night diff.", ColumnAlign.Right), new("duty", "Time of duty", ColumnAlign.Center), new("company", "Company / event"), new("signature", "Signature")]);

        var rows = new List<IReadOnlyList<TableCell>>();
        var no = 1;
        foreach (var t in ctx.Guards(ctx.Rows.Where(r => r.Worked)))
        {
            // One line per guard per event (or place) and time of duty, as each augmentation assignment is listed on its own.
            foreach (var duty in t.Rows.GroupBy(r => (Company: r.EventTag ?? r.Post, Duty: DutyLabel(r))))
            {
                var list = duty.ToList();
                var cells = new List<TableCell> { Count(no++), Text(t.Name) };
                cells.AddRange(dates.Select(d => Number(list.Where(r => r.Date == d).Sum(r => r.Regular + r.Overtime + r.Holiday), blankZero: true)));
                cells.AddRange([Number(list.Sum(r => r.Regular + r.Overtime + r.Holiday)), Number(list.Sum(r => r.Regular)), Number(list.Sum(r => r.Overtime)),
                    Number(list.Sum(r => r.NightDiff)), Text(duty.Key.Duty), Text(duty.Key.Company), TableCell.Empty]);
                rows.Add(cells);
            }
        }

        var perDay = new List<TableCell> { TableCell.Empty, Text($"Total no. of {ctx.Term("guards")} per day", true) };
        perDay.AddRange(dates.Select(d => Count(ctx.Rows.Where(r => r.Date == d && r.Worked).Select(r => r.GuardCode).Distinct().Count(), true)));
        perDay.AddRange([Number(ctx.Rows.Sum(r => r.Regular + r.Overtime + r.Holiday), true), Number(ctx.Rows.Sum(r => r.Regular), true),
            Number(ctx.Rows.Sum(r => r.Overtime), true), Number(ctx.Rows.Sum(r => r.NightDiff), true), TableCell.Empty, TableCell.Empty, TableCell.Empty]);

        var day = ctx.Rows.Where(r => !IsNight(r)).Sum(r => r.Regular + r.Overtime + r.Holiday);
        var night = ctx.Rows.Where(IsNight).Sum(r => r.Regular + r.Overtime + r.Holiday);
        return new DocumentSection(Type, SectionBuilders.Title(config, "AUGMENTATION SUMMARY"), config.Landscape,
        [
            new DocumentPage(null, SectionBuilders.WithSignatures(ctx, Type,
                new FieldsBlock([new Field("For", ctx.Period())], 1),
                new TableBlock(null, columns, rows, [perDay], Compact: true),
                new FieldsBlock([new Field("Total hours - DS", Number(day).Text), new Field("Total hours - NS", Number(night).Text), new Field("Total hours - augment", Number(day + night).Text)], 3))),
        ]);
    }

    private static string DutyLabel(AttendanceSnapshotRow r) =>
        r.TimeIn is { } i && r.TimeOut is { } o ? $"{i:HHmm}H-{o:HHmm}H" : r.Shift;
}

/// <summary>A list of the uploaded attachments that follow; the PDF appends the files themselves.</summary>
public sealed class UploadedAnnexesBuilder : ISectionBuilder
{
    public string Type => SectionTypes.UploadedAnnexes;

    public DocumentSection Build(SectionContext ctx, SectionConfig config)
    {
        if (ctx.Annexes.Count == 0)
            return new DocumentSection(Type, SectionBuilders.Title(config, "ATTACHMENTS"), config.Landscape, []);
        var columns = new List<TableColumn> { new("no", "No.", ColumnAlign.Center), new("title", "Attachment"), new("file", "File") };
        var rows = ctx.Annexes.Select((a, i) => (IReadOnlyList<TableCell>)[Count(i + 1), Text(a.Title), Text(a.FileName)]).ToList();
        return new DocumentSection(Type, SectionBuilders.Title(config, "ATTACHMENTS"), config.Landscape,
            [new DocumentPage(null, [new TableBlock(null, columns, rows, [])])]);
    }
}
