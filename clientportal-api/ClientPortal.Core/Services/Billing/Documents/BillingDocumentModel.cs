using System.Text.Json.Serialization;
using ClientPortal.Domain.Entities;

namespace ClientPortal.Core.Services.Billing.Documents;

/// <summary>
/// A time log as frozen on a format-priced invoice when it is generated, tagged with the billing line (group) it was priced under.
/// Field names match the older <see cref="SnapshotRow"/>, so the DTR-summary CSV reads both.
/// </summary>
public sealed record AttendanceSnapshotRow(
    string GroupKey,
    DateOnly Date,
    string Site,
    string Post,
    string GuardCode,
    string Guard,
    string Shift,
    DateTime? TimeIn,
    DateTime? TimeOut,
    decimal Regular,
    decimal Overtime,
    decimal NightDiff,
    decimal Holiday,
    int LateMinutes,
    int UndertimeMinutes,
    IReadOnlyList<SnapshotPunch> Punches,
    Guid RecordId = default,
    string DayType = DtrDayTypes.Regular,
    decimal LegalHoliday = 0,
    decimal SpecialHoliday = 0,
    decimal HolidayOvertime = 0,
    decimal RestDay = 0,
    bool Absent = false,
    decimal LeaveHours = 0,
    string? LeaveType = null,
    bool LeavePaid = false,
    string? ShiftKind = null,
    string? DeploymentRole = null,
    string? EventTag = null)
{
    /// <summary>A day with time or hours on it; absent, leave and rest days off are listed but not counted as shifts or manning.</summary>
    [JsonIgnore]
    public bool Worked => TimeIn is not null || TimeOut is not null || Regular + Overtime + Holiday > 0;

    /// <summary>
    /// Holiday hours on a special day. Snapshots frozen before the source split holidays carry only <see cref="Holiday"/>, which then
    /// counts as special (as those invoices were printed).
    /// </summary>
    [JsonIgnore]
    public decimal SpecialHolidayHours => LegalHoliday + SpecialHoliday == 0 ? Holiday : SpecialHoliday;

    [JsonIgnore]
    public decimal LegalHolidayHours => LegalHoliday;

    /// <summary>Overtime split by the kind of day it was worked on; <see cref="Overtime"/> includes all of them.</summary>
    [JsonIgnore]
    public decimal SpecialHolidayOvertime => DtrDayTypes.IsSpecial(DayType) ? HolidayOvertime : 0;

    [JsonIgnore]
    public decimal LegalHolidayOvertime => DtrDayTypes.IsLegal(DayType) ? HolidayOvertime : 0;

    [JsonIgnore]
    public decimal OrdinaryOvertime => Math.Max(0, Overtime - HolidayOvertime);

    [JsonIgnore]
    public decimal PaidLeaveHours => LeavePaid ? LeaveHours : 0;

    /// <summary>The code a calendar prints on a day without work: AB (absent), VL/SL/LV (leave), DO (day off), or empty.</summary>
    [JsonIgnore]
    public string DayOffCode =>
        Absent ? "AB"
        : LeaveHours > 0 ? LeaveCode(LeaveType)
        : DtrDayTypes.IsRestDay(DayType) ? "DO"
        : string.Empty;

    private static string LeaveCode(string? type) =>
        type is null ? "LV"
        : type.Contains("vacation", StringComparison.OrdinalIgnoreCase) ? "VL"
        : type.Contains("sick", StringComparison.OrdinalIgnoreCase) ? "SL"
        : "LV";
}

public sealed record SnapshotPunch(DateTime At, string Kind);

/// <summary>
/// A billing packet laid out as data: a header and sections, each section made of pages of blocks. The PDF renderer draws it and the
/// web apps turn it into an Excel workbook (one sheet per section), so both show exactly the same figures.
/// </summary>
public sealed record BillingDocument(DocumentHeader Header, IReadOnlyList<DocumentSection> Sections, IReadOnlyList<AnnexRef> Annexes);

public sealed record DocumentHeader(
    string AgencyName,
    string Title,
    string ClientName,
    string? ClientAddress,
    string? ClientTin,
    string? ScopeLabel,
    string? ReferenceNo,
    string? InvoiceNumber,
    DateOnly InvoiceDate,
    DateOnly PeriodFrom,
    DateOnly PeriodTo,
    string Status);

public sealed record DocumentSection(string Type, string Title, bool Landscape, IReadOnlyList<DocumentPage> Pages);

public sealed record DocumentPage(string? Heading, IReadOnlyList<DocumentBlock> Blocks);

/// <summary>An uploaded attachment to append after the generated sections.</summary>
public sealed record AnnexRef(Guid Id, string Title, string FileName, string ContentType);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(FieldsBlock), "fields")]
[JsonDerivedType(typeof(TableBlock), "table")]
[JsonDerivedType(typeof(AmountsBlock), "amounts")]
[JsonDerivedType(typeof(SignaturesBlock), "signatures")]
[JsonDerivedType(typeof(NoteBlock), "note")]
public abstract record DocumentBlock;

public sealed record Field(string Label, string Value);

/// <summary>Label/value pairs ("Billed to", "Period covered"), laid out in <see cref="Columns"/> columns.</summary>
public sealed record FieldsBlock(IReadOnlyList<Field> Fields, int Columns = 1) : DocumentBlock;

public enum ColumnAlign
{
    Left = 0,
    Right = 1,
    Center = 2,
}

public sealed record TableColumn(string Key, string Label, ColumnAlign Align = ColumnAlign.Left, string? Group = null);

/// <summary>A table cell: the text shown, and the number behind it (for spreadsheets). <see cref="Shade"/> greys the cell (day off, absent).</summary>
public sealed record TableCell(string Text, decimal? Number = null, bool Bold = false, bool Shade = false)
{
    public static TableCell Empty { get; } = new(string.Empty);
}

public sealed record TableBlock(
    string? Caption,
    IReadOnlyList<TableColumn> Columns,
    IReadOnlyList<IReadOnlyList<TableCell>> Rows,
    IReadOnlyList<IReadOnlyList<TableCell>> Footer,
    bool Compact = false) : DocumentBlock;

public enum AmountEmphasis
{
    Normal = 0,
    Subtotal = 1,
    Total = 2,
}

public sealed record AmountLine(string Label, decimal Amount, decimal? Quantity = null, string? Unit = null, decimal? Rate = null, AmountEmphasis Emphasis = AmountEmphasis.Normal);

public sealed record AmountsBlock(string? Caption, IReadOnlyList<AmountLine> Lines) : DocumentBlock;

public sealed record Signature(string Label, string? Name, string? Title, string? Organization);

public sealed record SignaturesBlock(IReadOnlyList<Signature> Signatures) : DocumentBlock;

public sealed record NoteBlock(string Text) : DocumentBlock;
