using System.Text.Json;
using System.Text.Json.Serialization;
using ClientPortal.Core.Abstractions;

namespace ClientPortal.Core.Services.Billing.Formats;

/// <summary>
/// One section of a billing packet, in print order. <see cref="Columns"/> picks and orders the columns of the section's table (from the
/// section type's catalogue); <see cref="FillerRows"/> pads tables with empty rows the way paper forms are laid out.
/// </summary>
public sealed record SectionConfig(
    string Type,
    string? Title = null,
    IReadOnlyList<string>? Columns = null,
    int FillerRows = 0,
    bool Landscape = false,
    bool ClientVisible = true,
    IReadOnlyDictionary<string, string>? Options = null);

public enum SignatorySide
{
    Agency = 0,
    Client = 1,
}

/// <summary>Fills a signature slot from the invoice's own workflow instead of a fixed name.</summary>
public enum SignatoryWorkflowRole
{
    None = 0,

    /// <summary>The person who prepared (generated) the invoice.</summary>
    Preparer = 1,

    /// <summary>The person who approved the invoice.</summary>
    Approver = 2,
}

/// <summary>A signature slot ("Prepared by", "Checked & approved by"). <see cref="Sections"/> lists the section types it prints on; null = every section that has signatures.</summary>
public sealed record SignatorySlot(
    string Label,
    SignatorySide Side,
    string? Name = null,
    string? Title = null,
    string? Organization = null,
    IReadOnlyList<string>? Sections = null,
    SignatoryWorkflowRole WorkflowRole = SignatoryWorkflowRole.None);

/// <summary>An arrangement's override of a slot's signer, matched by label (the client's own officers).</summary>
public sealed record SignatoryOverride(string Label, string? Name, string? Title, string? Organization);

public sealed record SectionColumn(string Key, string Label);

public sealed record SectionOption(string Key, string Label, string Default);

/// <summary>What a section type is, which columns it can show, and which options it takes. The format editor reads this catalogue.</summary>
public sealed record SectionType(
    string Key,
    string Name,
    string Description,
    IReadOnlyList<SectionColumn> Columns,
    IReadOnlyList<string> DefaultColumns,
    IReadOnlyList<SectionOption> Options,
    bool HasSignatures);

public static class SectionTypes
{
    public const string CoverSummary = "cover-summary";
    public const string StatementOfAccount = "statement-of-account";
    public const string AttendanceSummary = "attendance-summary";
    public const string PayrollSummaryHours = "payroll-summary-hours";
    public const string DtrGrid = "dtr-grid";
    public const string WorkSummaryByDayType = "work-summary-by-day-type";
    public const string Timesheet = "timesheet";
    public const string DetachmentCalendar = "detachment-calendar";
    public const string AugmentationSheet = "augmentation-sheet";
    public const string UploadedAnnexes = "uploaded-annexes";

    private static SectionColumn C(string key, string label) => new(key, label);
    private static SectionOption O(string key, string label, string @default) => new(key, label, @default);

    public static IReadOnlyList<SectionType> All { get; } =
    [
        new(CoverSummary, "Billing summary", "The cover page: one line per group (area/shift, BS/SI number, headcount or hours, rate, total), then agency fee, VAT and withholding.",
            [C("area", "Area assigned"), C("reference", "BS/SI no."), C("headcount", "No. of guards"), C("hours", "Total hrs/shift"), C("rate", "Rate/SG/month"), C("total", "Total")],
            ["area", "reference", "headcount", "rate", "total"],
            [O("costSummary", "Show the cost summary (contract cost less vacant post-days)", "false"), O("vatSales", "Show VATable / VAT-exempt sales", "true")], true),
        new(StatementOfAccount, "Statement of account", "One page per group: the contract figures, the computation lines and an employee hours table.",
            [C("name", "Names"), C("regularDays", "Regular days"), C("regularHours", "Regular hours"), C("overtime", "OT regular"), C("additionalOvertime", "Add OT"),
             C("sundayOvertime", "OT Sunday"), C("specialHoliday", "Special holiday"), C("specialHolidayOvertime", "SP hol OT"), C("legalHoliday", "Legal holiday"), C("nightDiff", "Night premium")],
            ["name", "regularDays", "regularHours", "overtime", "additionalOvertime", "specialHoliday", "specialHolidayOvertime", "nightDiff"],
            [O("groupBy", "One page per", "group")], true),
        new(AttendanceSummary, "Attendance summary", "Per employee: rate per day x days, with holiday and overtime amounts.",
            [C("name", "Name of employees"), C("ratePerDay", "Rate per day"), C("days", "No. of days"), C("amount", "Amount"), C("holidayRate", "Rate/hr"),
             C("holidayHours", "Holiday # of hrs"), C("holidayAmount", "Holiday amount"), C("overtimeHours", "OT # of hrs"), C("overtimeAmount", "OT amount"), C("total", "Total")],
            ["name", "ratePerDay", "days", "amount", "holidayRate", "holidayHours", "holidayAmount", "overtimeHours", "overtimeAmount", "total"],
            [], true),
        new(PayrollSummaryHours, "Payroll summary (hours)", "Per employee hours: equivalent daily rate, paid leave/holiday, regular, overtime by day type and night differential, with totals in hours and days.",
            [C("name", "Name"), C("equivalentDailyRate", "Equivalent daily rate"), C("paidLeave", "Paid VL/holiday"), C("regularHours", "Regular hours"),
             C("overtime", "OT regular"), C("specialHoliday", "Special"), C("legalHoliday", "Legal"), C("nightDiff", "Night diff (hours)")],
            ["name", "equivalentDailyRate", "paidLeave", "regularHours", "overtime", "specialHoliday", "legalHoliday", "nightDiff"],
            [O("totalsInDays", "Show totals in days as well as hours", "true")], false),
        new(DtrGrid, "Daily time record summary", "Rows of employees, a column per day (split day/night shift), totals, manning per day, legend and summary.",
            [], [],
            [O("splitShifts", "Split each day into DS/NS", "true"), O("showLate", "Show late hours", "true"), O("signatureColumn", "Employee signature column", "true")], true),
        new(WorkSummaryByDayType, "Work summary by day type", "Per employee: regular day, special holiday and legal holiday hours, each for day and night shift.",
            [], [], [], true),
        new(Timesheet, "Timesheet report", "Raw time-in/time-out punches per employee, with a verification box.", [], [], [O("verificationBox", "Verification box", "true")], false),
        new(DetachmentCalendar, "Detachment DTR", "A calendar per employee with hours per day and codes (DO day off, VL leave, AB absent).", [], [], [], true),
        new(AugmentationSheet, "Augmentation summary", "A calendar of augmentation hours per guard, with time of duty and the event or requesting company.", [], [], [], true),
        new(UploadedAnnexes, "Uploaded attachments", "The invoice's uploaded files (signed forms, OT requests, missed-log forms), in their order.", [], [], [], false),
    ];

    public static SectionType? Find(string key) => All.FirstOrDefault(t => t.Key == key);
}

/// <summary>Reads, writes and validates the JSON documents kept on a billing format.</summary>
public static class FormatDocument
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public const int MaxSections = 20;
    public const int MaxSignatories = 12;

    public static IReadOnlyList<SectionConfig> ReadSections(string? json) => Read<List<SectionConfig>>(json) ?? [];
    public static IReadOnlyList<SignatorySlot> ReadSignatories(string? json) => Read<List<SignatorySlot>>(json) ?? [];
    public static IReadOnlyList<SignatoryOverride> ReadOverrides(string? json) => Read<List<SignatoryOverride>>(json) ?? [];
    public static IReadOnlyDictionary<string, string> ReadTerminology(string? json) => Read<Dictionary<string, string>>(json) ?? [];

    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Json);

    private static T? Read<T>(string? json) where T : class =>
        string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<T>(json, Json);

    /// <summary>Normalises the sections (known types, catalogue columns, sane limits); throws a readable error otherwise.</summary>
    public static IReadOnlyList<SectionConfig> ValidateSections(IReadOnlyList<SectionConfig>? sections)
    {
        if (sections is null || sections.Count == 0)
            throw new PortalException("Add at least one section to the billing packet.");
        if (sections.Count > MaxSections)
            throw new PortalException($"A billing packet can have at most {MaxSections} sections.");

        var result = new List<SectionConfig>();
        foreach (var s in sections)
        {
            var type = SectionTypes.Find(s.Type) ?? throw new PortalException($"Unknown section type '{s.Type}'.");
            if (s.FillerRows is < 0 or > 60)
                throw new PortalException($"{type.Name}: empty rows must be between 0 and 60.");

            IReadOnlyList<string>? columns = null;
            if (type.Columns.Count > 0)
            {
                var picked = (s.Columns is { Count: > 0 } ? s.Columns : type.DefaultColumns).Distinct().ToList();
                var unknown = picked.Where(c => type.Columns.All(k => k.Key != c)).ToList();
                if (unknown.Count > 0)
                    throw new PortalException($"{type.Name}: unknown column(s) {string.Join(", ", unknown)}.");
                columns = picked;
            }

            var options = (s.Options ?? new Dictionary<string, string>())
                .Where(o => type.Options.Any(k => k.Key == o.Key))
                .ToDictionary(o => o.Key, o => o.Value.Trim());
            var title = string.IsNullOrWhiteSpace(s.Title) ? null : Limit(s.Title, 120);
            result.Add(new SectionConfig(type.Key, title, columns, s.FillerRows, s.Landscape, s.ClientVisible, options));
        }
        return result;
    }

    public static IReadOnlyList<SignatorySlot> ValidateSignatories(IReadOnlyList<SignatorySlot>? slots)
    {
        slots ??= [];
        if (slots.Count > MaxSignatories)
            throw new PortalException($"A format can have at most {MaxSignatories} signature slots.");
        var result = new List<SignatorySlot>();
        foreach (var s in slots)
        {
            if (string.IsNullOrWhiteSpace(s.Label))
                throw new PortalException("Every signature slot needs a label (for example \"Prepared by\").");
            var unknown = (s.Sections ?? []).Where(k => SectionTypes.Find(k) is null).ToList();
            if (unknown.Count > 0)
                throw new PortalException($"Signature slot '{s.Label}' refers to unknown section(s) {string.Join(", ", unknown)}.");
            result.Add(new SignatorySlot(Limit(s.Label, 60), s.Side, Clean(s.Name, 120), Clean(s.Title, 120), Clean(s.Organization, 200),
                s.Sections is { Count: > 0 } ? s.Sections.Distinct().ToList() : null, s.WorkflowRole));
        }
        if (result.Select(s => s.Label.ToLowerInvariant()).Distinct().Count() != result.Count)
            throw new PortalException("Two signature slots have the same label. Give each slot its own label.");
        return result;
    }

    public static IReadOnlyList<SignatoryOverride> ValidateOverrides(IReadOnlyList<SignatoryOverride>? overrides) =>
        (overrides ?? [])
        .Where(o => !string.IsNullOrWhiteSpace(o.Label))
        .Select(o => new SignatoryOverride(Limit(o.Label, 60), Clean(o.Name, 120), Clean(o.Title, 120), Clean(o.Organization, 200)))
        .Take(MaxSignatories)
        .ToList();

    public static IReadOnlyDictionary<string, string> ValidateTerminology(IReadOnlyDictionary<string, string>? terms) =>
        (terms ?? new Dictionary<string, string>())
        .Where(t => !string.IsNullOrWhiteSpace(t.Key) && !string.IsNullOrWhiteSpace(t.Value))
        .Take(40)
        .ToDictionary(t => Limit(t.Key.ToLowerInvariant(), 40), t => Limit(t.Value, 60));

    /// <summary>The slots with an arrangement's overrides applied (matched by label, ignoring case).</summary>
    public static IReadOnlyList<SignatorySlot> ApplyOverrides(IReadOnlyList<SignatorySlot> slots, IReadOnlyList<SignatoryOverride> overrides) =>
        slots.Select(s =>
        {
            var o = overrides.FirstOrDefault(x => string.Equals(x.Label, s.Label, StringComparison.OrdinalIgnoreCase));
            return o is null ? s : s with { Name = o.Name ?? s.Name, Title = o.Title ?? s.Title, Organization = o.Organization ?? s.Organization };
        }).ToList();

    private static string Limit(string value, int max)
    {
        var v = value.Trim();
        return v.Length <= max ? v : v[..max];
    }

    private static string? Clean(string? value, int max) => string.IsNullOrWhiteSpace(value) ? null : Limit(value, max);
}
