using System.Globalization;
using ClientPortal.Core.Services.Billing.Formats;
using ClientPortal.Core.Services.Billing.Pricing;
using ClientPortal.Domain.Entities;

namespace ClientPortal.Core.Services.Billing.Documents;

/// <summary>A guard's totals over a set of time logs.</summary>
public sealed record GuardTotals(
    string Code, string Name, decimal Regular, decimal Overtime, decimal NightDiff, decimal Holiday, decimal LateDay, decimal LateNight, int DayShifts, int NightShifts,
    IReadOnlyList<AttendanceSnapshotRow> Rows)
{
    public decimal Hours => Regular + Overtime + Holiday;

    public decimal LegalHoliday => Rows.Sum(r => r.LegalHolidayHours);
    public decimal SpecialHoliday => Rows.Sum(r => r.SpecialHolidayHours);
    public decimal LegalHolidayOvertime => Rows.Sum(r => r.LegalHolidayOvertime);
    public decimal SpecialHolidayOvertime => Rows.Sum(r => r.SpecialHolidayOvertime);
    public decimal OrdinaryOvertime => Rows.Sum(r => r.OrdinaryOvertime);
    public decimal RestDay => Rows.Sum(r => r.RestDay);
    public decimal PaidLeave => Rows.Sum(r => r.PaidLeaveHours);
    public int AbsentDays => Rows.Count(r => r.Absent);
}

/// <summary>Everything a section builder reads: the frozen format and pricing, the frozen time logs, the header and who prepared/approved.</summary>
public sealed class SectionContext(
    InvoiceFormatSnapshot format,
    PricedResult result,
    IReadOnlyList<AttendanceSnapshotRow> rows,
    DocumentHeader header,
    string? preparedBy,
    string? approvedBy,
    IReadOnlyList<AnnexRef> annexes)
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    public InvoiceFormatSnapshot Format { get; } = format;
    public PricedResult Result { get; } = result;
    public IReadOnlyList<AttendanceSnapshotRow> Rows { get; } = rows;
    public DocumentHeader Header { get; } = header;
    public IReadOnlyList<AnnexRef> Annexes { get; } = annexes;
    public PricingParams Params => Format.Params;

    /// <summary>A word as the agency calls it ("guards" → "personnel"), keeping the caller's capitalisation of the first letter.</summary>
    public string Term(string word)
    {
        if (!Format.Terminology.TryGetValue(word.ToLowerInvariant(), out var replacement))
            return word;
        return char.IsUpper(word[0]) ? char.ToUpperInvariant(replacement[0]) + replacement[1..] : replacement;
    }

    public GroupSnapshot? Group(string key) => Format.Groups.FirstOrDefault(g => g.Key == key);

    public IReadOnlyList<AttendanceSnapshotRow> RowsOf(string groupKey) => Rows.Where(r => r.GroupKey == groupKey).ToList();

    public IReadOnlyList<DateOnly> Dates()
    {
        var days = Header.PeriodTo.DayNumber - Header.PeriodFrom.DayNumber + 1;
        return Enumerable.Range(0, Math.Max(0, Math.Min(days, 62))).Select(Header.PeriodFrom.AddDays).ToList();
    }

    /// <summary>Night shift: as the source says, else the shift is named so, or it starts in the evening or before dawn.</summary>
    public static bool IsNight(AttendanceSnapshotRow r)
    {
        if (r.ShiftKind is { } kind)
            return kind.Equals("Night", StringComparison.OrdinalIgnoreCase);
        var shift = r.Shift.Trim();
        if (shift.Contains("night", StringComparison.OrdinalIgnoreCase) || shift.Equals("NS", StringComparison.OrdinalIgnoreCase) || shift.Equals("N", StringComparison.OrdinalIgnoreCase))
            return true;
        if (shift.Contains("day", StringComparison.OrdinalIgnoreCase) || shift.Equals("DS", StringComparison.OrdinalIgnoreCase))
            return false;
        return r.TimeIn is { } t && (t.Hour >= 17 || t.Hour < 4);
    }

    public IReadOnlyList<GuardTotals> Guards(IEnumerable<AttendanceSnapshotRow> rows) =>
        rows.GroupBy(r => (r.GuardCode, r.Guard))
            .Select(g =>
            {
                var list = g.OrderBy(r => r.Date).ToList();
                return new GuardTotals(g.Key.GuardCode, g.Key.Guard, list.Sum(r => r.Regular), list.Sum(r => r.Overtime), list.Sum(r => r.NightDiff), list.Sum(r => r.Holiday),
                    list.Where(r => !IsNight(r)).Sum(r => r.LateMinutes) / 60m, list.Where(IsNight).Sum(r => r.LateMinutes) / 60m,
                    list.Count(r => r.Worked && !IsNight(r)), list.Count(r => r.Worked && IsNight(r)), list);
            })
            .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public decimal Days(decimal regularHours) => Params.RegularHoursPerDay > 0 ? regularHours / Params.RegularHoursPerDay : 0;

    /// <summary>The group's rate as a daily amount (monthly / days per month, or hourly x hours per day).</summary>
    public decimal DailyRate(GroupSnapshot g) => g.Basis switch
    {
        RateBasis.MonthlyPerHead => g.Amount / Params.DaysPerMonth,
        RateBasis.DailyPerHead => g.Amount,
        _ => g.Amount * Params.HoursPerDay,
    };

    /// <summary>The rate printed as "contract rate per month": the all-in rate when one was given, otherwise the priced amount as a monthly figure.</summary>
    public decimal MonthlyDisplayRate(GroupSnapshot g) => g.DisplayRate ?? g.Basis switch
    {
        RateBasis.MonthlyPerHead => g.Amount,
        RateBasis.DailyPerHead => g.Amount * Params.DaysPerMonth,
        _ => g.Amount * Params.HoursPerDay * Params.DaysPerMonth,
    };

    // ---- shared blocks -------------------------------------------------------------------------------------------

    public FieldsBlock HeaderFields(params Field[] extra)
    {
        var fields = new List<Field>();
        if (!string.IsNullOrWhiteSpace(Header.ReferenceNo)) fields.Add(new Field("Reference", Header.ReferenceNo));
        if (!string.IsNullOrWhiteSpace(Header.InvoiceNumber)) fields.Add(new Field("BS/SI no.", Header.InvoiceNumber));
        fields.Add(new Field("Date", Date(Header.InvoiceDate)));
        fields.Add(new Field("Billed to", Header.ClientName));
        if (!string.IsNullOrWhiteSpace(Header.ClientAddress)) fields.Add(new Field("Address", Header.ClientAddress));
        if (!string.IsNullOrWhiteSpace(Header.ClientTin)) fields.Add(new Field("TIN", Header.ClientTin));
        if (!string.IsNullOrWhiteSpace(Header.ScopeLabel)) fields.Add(new Field("Area", Header.ScopeLabel));
        fields.Add(new Field("Period covered", Period()));
        fields.AddRange(extra);
        return new FieldsBlock(fields, 2);
    }

    /// <summary>The signature slots for a section type, with the preparer and approver filled from the invoice's own workflow.</summary>
    public SignaturesBlock? Signatures(string sectionType)
    {
        var type = SectionTypes.Find(sectionType);
        var slots = Format.Signatories
            .Where(s => s.Sections is { Count: > 0 } ? s.Sections.Contains(sectionType) : type?.HasSignatures == true)
            .Select(s => new Signature(s.Label, s.WorkflowRole switch
            {
                SignatoryWorkflowRole.Preparer => s.Name ?? preparedBy,
                SignatoryWorkflowRole.Approver => s.Name ?? approvedBy,
                _ => s.Name,
            }, s.Title, s.Organization ?? (s.Side == SignatorySide.Agency ? Header.AgencyName : Header.ClientName)))
            .ToList();
        return slots.Count == 0 ? null : new SignaturesBlock(slots);
    }

    public static TableCell Text(string text, bool bold = false) => new(text, null, bold);

    public static TableCell Money(decimal value, bool bold = false) => new(FormatMoney(value), value, bold);

    /// <summary>Hours or days; blank for zero when <paramref name="blankZero"/> (calendar grids).</summary>
    public static TableCell Number(decimal value, bool bold = false, bool blankZero = false) =>
        // Calendar grids are narrow: "12" or "7.5" rather than "12.00".
        new(blankZero ? value == 0 ? string.Empty : value.ToString("#,##0.##", En) : value.ToString("#,##0.00", En), value, bold);

    public static TableCell Count(decimal value, bool bold = false) => new(value.ToString("#,##0.##", En), value, bold);

    public static string FormatMoney(decimal value) =>
        value < 0 ? $"({Math.Abs(value).ToString("#,##0.00", En)})" : value.ToString("#,##0.00", En);

    public static string Percent(decimal fraction) => (fraction * 100).ToString("0.##", En) + "%";

    public static string Date(DateOnly date) => date.ToString("MMMM d, yyyy", En);

    public string Period() =>
        Header.PeriodFrom.Year == Header.PeriodTo.Year && Header.PeriodFrom.Month == Header.PeriodTo.Month
            ? $"{Header.PeriodFrom.ToString("MMMM", En)} {Header.PeriodFrom.Day:00} - {Header.PeriodTo.Day:00}, {Header.PeriodTo.Year}"
            : $"{Date(Header.PeriodFrom)} - {Date(Header.PeriodTo)}";

    public static string DayLabel(DateOnly d) => d.Day.ToString("00");

    public static string Weekday(DateOnly d) => d.ToString("ddd", En);

    public static IEnumerable<IReadOnlyList<TableCell>> Filler(int count, int columns) =>
        Enumerable.Range(0, Math.Max(0, count)).Select(_ => (IReadOnlyList<TableCell>)Enumerable.Repeat(TableCell.Empty, columns).ToList());
}
