using ClientPortal.Domain.Entities;
using static ClientPortal.Core.Services.Billing.Formats.SectionTypes;

namespace ClientPortal.Core.Services.Billing.Formats;

/// <summary>
/// A built-in billing format, modelled on a real client billing. Every agency gets one locked format per preset (its <see cref="BillingFormat.PresetKey"/>);
/// to change one, the agency copies it into a custom format.
/// </summary>
public sealed record FormatPreset(
    string Key,
    string Name,
    string Description,
    string Title,
    PricingMethod Method,
    bool Inclusive,
    decimal HoursPerDay,
    AgencyFeeMode AgencyFeeMode,
    decimal AgencyFeeRate,
    RoundingMode Rounding,
    IReadOnlyList<SectionConfig> Sections,
    IReadOnlyList<SignatorySlot> Signatories)
{
    public BillingFormat ToFormat(Guid agencyId, string name, string actor, DateTime now)
    {
        var format = new BillingFormat { AgencyId = agencyId, Name = name, PresetKey = Key, UpdatedBy = actor, CreatedAt = now, UpdatedAt = now };
        ApplyTo(format);
        return format;
    }

    /// <summary>Sets every pricing, layout and wording setting of the format to this preset's. Returns false when it already matched.</summary>
    public bool ApplyTo(BillingFormat format)
    {
        var target = Target();
        if (Settings.Of(format) == target)
            return false;

        format.Description = target.Description;
        format.Title = target.Title;
        format.Method = target.Method;
        format.Inclusive = target.Inclusive;
        format.CutoffsPerMonth = target.CutoffsPerMonth;
        format.DaysPerMonth = target.DaysPerMonth;
        format.HoursPerDay = target.HoursPerDay;
        format.RegularHoursPerDay = target.RegularHoursPerDay;
        format.OvertimeMultiplier = target.OvertimeMultiplier;
        format.HolidayMultiplier = target.HolidayMultiplier;
        format.NightDiffRate = target.NightDiffRate;
        format.AgencyFeeMode = target.AgencyFeeMode;
        format.AgencyFeeRate = target.AgencyFeeRate;
        format.VatBase = target.VatBase;
        format.VatRate = target.VatRate;
        format.WithholdingBase = target.WithholdingBase;
        format.WithholdingRate = target.WithholdingRate;
        format.Rounding = target.Rounding;
        format.SectionsJson = target.SectionsJson;
        format.SignatoriesJson = target.SignatoriesJson;
        format.TerminologyJson = target.TerminologyJson;
        return true;
    }

    /// <summary>The preset's settings; what it leaves out keeps the entity's defaults (two cutoffs, 30 days, 12% VAT on the fee, 2% withholding).</summary>
    private Settings Target() => Settings.Of(new BillingFormat
    {
        Description = Description, Title = Title, Method = Method, Inclusive = Inclusive, HoursPerDay = HoursPerDay, RegularHoursPerDay = Math.Min(8, HoursPerDay),
        AgencyFeeMode = AgencyFeeMode, AgencyFeeRate = AgencyFeeRate, Rounding = Rounding, SectionsJson = FormatDocument.Write(Sections),
        SignatoriesJson = FormatDocument.Write(Signatories), TerminologyJson = null,
    });

    private sealed record Settings(
        string? Description, string Title, PricingMethod Method, bool Inclusive, int CutoffsPerMonth, decimal DaysPerMonth, decimal HoursPerDay,
        decimal RegularHoursPerDay, decimal OvertimeMultiplier, decimal HolidayMultiplier, decimal NightDiffRate, AgencyFeeMode AgencyFeeMode,
        decimal AgencyFeeRate, TaxBase VatBase, decimal VatRate, TaxBase WithholdingBase, decimal WithholdingRate, RoundingMode Rounding,
        string SectionsJson, string SignatoriesJson, string? TerminologyJson)
    {
        public static Settings Of(BillingFormat f) => new(
            f.Description, f.Title, f.Method, f.Inclusive, f.CutoffsPerMonth, f.DaysPerMonth, f.HoursPerDay, f.RegularHoursPerDay, f.OvertimeMultiplier,
            f.HolidayMultiplier, f.NightDiffRate, f.AgencyFeeMode, f.AgencyFeeRate, f.VatBase, f.VatRate, f.WithholdingBase, f.WithholdingRate, f.Rounding,
            f.SectionsJson, f.SignatoriesJson, f.TerminologyJson);
    }
}

public static class FormatPresets
{
    private static SignatorySlot Agency(string label, SignatoryWorkflowRole role = SignatoryWorkflowRole.None, string? title = null) =>
        new(label, SignatorySide.Agency, Title: title, WorkflowRole: role);

    private static SignatorySlot ClientSigner(string label) => new(label, SignatorySide.Client);

    private static readonly SignatorySlot[] StandardSigners =
    [
        Agency("Prepared by", SignatoryWorkflowRole.Preparer), Agency("Approved by", SignatoryWorkflowRole.Approver),
        Agency("Noted by"), ClientSigner("Checked & approved by"),
    ];

    public static IReadOnlyList<FormatPreset> All { get; } =
    [
        new("contract-deduction", "Contract rate with deductions",
            "Headcount x monthly rate per cutoff, less late/absent hours and overtime not rendered. Agency fee 17% of the personnel amount, VAT on the fee only. Packet: billing summary, statement of account per shift, payroll summary, DTR summary grid.",
            "BILLING SUMMARY", PricingMethod.ContractDeduction, false, 12, AgencyFeeMode.PercentOfBase, 0.17m, RoundingMode.FullPrecision,
            [
                new(CoverSummary, Options: new Dictionary<string, string> { ["costSummary"] = "true", ["vatSales"] = "true" }),
                new(StatementOfAccount, FillerRows: 5), new(PayrollSummaryHours), new(DtrGrid, Landscape: true), new(UploadedAnnexes),
            ],
            StandardSigners),
        new("contract-inclusive-fixed-fee", "All-in contract rate, fixed agency fee",
            "The monthly rate already includes the agency fee and VAT; the fee is a fixed amount per guard from the contract's cost structure. 8-hour shifts.",
            "BILLING SUMMARY", PricingMethod.ContractDeduction, true, 8, AgencyFeeMode.FixedPerHeadMonthly, 0, RoundingMode.FullPrecision,
            [new(CoverSummary), new(StatementOfAccount, FillerRows: 7), new(UploadedAnnexes)],
            [Agency("Prepared by", SignatoryWorkflowRole.Preparer), Agency("Approved by", SignatoryWorkflowRole.Approver), ClientSigner("Recommending approval"), ClientSigner("Approved by (client)")]),
        new("daily-actual", "Daily rate x days worked",
            "Days actually worked x daily rate, with holiday and overtime hours. Agency fee 20%, VAT on the fee. Packet: statement of account per branch, attendance summary per shift, payroll summary.",
            "STATEMENT OF ACCOUNT", PricingMethod.DailyActual, false, 12, AgencyFeeMode.PercentOfBase, 0.20m, RoundingMode.FullPrecision,
            [new(StatementOfAccount, Columns: ["name", "regularDays", "regularHours", "overtime"]), new(AttendanceSummary, FillerRows: 10), new(PayrollSummaryHours), new(UploadedAnnexes)],
            [Agency("Prepared by", SignatoryWorkflowRole.Preparer), Agency("Checked by"), Agency("Approved by", SignatoryWorkflowRole.Approver),
             ClientSigner("Verified by"), ClientSigner("Verified by (security)"), ClientSigner("Confirmed by")]),
        new("required-vs-actual", "Required vs actual hours by position",
            "Per position and day type, the required days/hours/overtime against the hours actually worked; the difference is added or deducted. Agency fee 20%, every step rounded.",
            "BILLING STATEMENT", PricingMethod.RequiredVsActual, false, 12, AgencyFeeMode.PercentOfBase, 0.20m, RoundingMode.RoundEachStep,
            [new(CoverSummary), new(PayrollSummaryHours), new(WorkSummaryByDayType, Landscape: true), new(Timesheet), new(DetachmentCalendar, Landscape: true), new(UploadedAnnexes)],
            [Agency("Prepared by", SignatoryWorkflowRole.Preparer), Agency("Approved by", SignatoryWorkflowRole.Approver), ClientSigner("Checked by"), ClientSigner("Approved by (client)")]),
        new("holiday-premium", "Holiday premium statement",
            "A separate statement for holidays not included in the contract: holiday guard-days x premium per day, per position. Agency fee 20%.",
            "BILLING STATEMENT - SPECIAL HOLIDAY", PricingMethod.HolidayPremium, false, 12, AgencyFeeMode.PercentOfBase, 0.20m, RoundingMode.FullPrecision,
            [new(CoverSummary), new(WorkSummaryByDayType, Landscape: true)],
            [Agency("Prepared by", SignatoryWorkflowRole.Preparer), Agency("Approved by", SignatoryWorkflowRole.Approver), ClientSigner("Checked by"), ClientSigner("Approved by (client)")]),
        new("hourly-augmentation", "Augmentation hours",
            "Extra guards for events or short-staffed days: hours rendered x hourly rate (monthly / 30 / 12), then a 17% agency fee and VAT on the fee. Packet: summary, statement per shift, augmentation calendar, payroll summary.",
            "AUGMENTATION - BILLING SUMMARY", PricingMethod.HourlyActual, false, 12, AgencyFeeMode.PercentOfBase, 0.17m, RoundingMode.FullPrecision,
            [
                new(CoverSummary, Columns: ["area", "reference", "hours", "rate", "total"], Options: new Dictionary<string, string> { ["vatSales"] = "true" }),
                new(StatementOfAccount, FillerRows: 15), new(AugmentationSheet, Landscape: true), new(PayrollSummaryHours), new(UploadedAnnexes),
            ],
            StandardSigners),
        new("fixed-inclusive", "Fixed monthly billing",
            "A fixed amount per unit (K9 team, equipment, flat service) per cutoff, not based on attendance. The amount includes a fixed agency fee and VAT; every step rounded.",
            "BILLING STATEMENT", PricingMethod.Fixed, true, 12, AgencyFeeMode.FixedPerHeadMonthly, 0, RoundingMode.RoundEachStep,
            [new(CoverSummary)],
            StandardSigners),
    ];

    public static FormatPreset? Find(string key) => All.FirstOrDefault(p => p.Key == key);
}
