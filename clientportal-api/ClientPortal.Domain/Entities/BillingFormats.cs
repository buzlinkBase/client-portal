namespace ClientPortal.Domain.Entities;

/// <summary>How a billing arrangement turns contract rates and attendance into an amount.</summary>
public enum PricingMethod
{
    /// <summary>Contracted headcount x monthly rate per cutoff, less the hours not rendered (late, absent, undertime, missed overtime).</summary>
    ContractDeduction = 0,

    /// <summary>Contracted headcount x monthly rate per cutoff, plus or minus the difference between required and actual hours.</summary>
    RequiredVsActual = 1,

    /// <summary>Days actually worked x daily rate, plus holiday, overtime and night-differential hours.</summary>
    DailyActual = 2,

    /// <summary>Hours actually worked x hourly rate (augmentation, events, on-call).</summary>
    HourlyActual = 3,

    /// <summary>A fixed amount per unit per cutoff, not based on attendance.</summary>
    Fixed = 4,

    /// <summary>Holiday guard-days x premium per day, billed on its own statement.</summary>
    HolidayPremium = 5,
}

public enum RateBasis
{
    MonthlyPerHead = 0,
    DailyPerHead = 1,
    Hourly = 2,
}

public enum AgencyFeeMode
{
    None = 0,

    /// <summary>A percentage of the amount paid to personnel.</summary>
    PercentOfBase = 1,

    /// <summary>A fixed amount per head per month, taken from the contract's cost structure.</summary>
    FixedPerHeadMonthly = 2,
}

/// <summary>What a tax is computed on.</summary>
public enum TaxBase
{
    None = 0,

    /// <summary>The agency fee only: the amount paid to personnel is a VAT-exempt pass-through.</summary>
    AgencyFee = 1,

    /// <summary>Personnel amount plus agency fee.</summary>
    Total = 2,
}

public enum RoundingMode
{
    /// <summary>Full precision all the way; only displayed figures are rounded.</summary>
    FullPrecision = 0,

    /// <summary>Every line, fee and tax is rounded to centavos before it is added up.</summary>
    RoundEachStep = 1,

    /// <summary>The per-day fee and VAT are rounded to centavos first, then multiplied by the days.</summary>
    RoundUnitRates = 2,
}

/// <summary>
/// A reusable billing format of an agency: how amounts are priced (method, fees, taxes, rounding) and what the billing packet contains
/// (sections, signatories, wording). One format serves many clients. Saving a change bumps <see cref="Version"/>; invoices keep a copy of
/// the settings they were generated with, so a later edit never changes an invoice already prepared.
/// </summary>
public class BillingFormat : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }

    /// <summary>The heading printed on the billing summary ("BILLING STATEMENT", "STATEMENT OF ACCOUNT").</summary>
    public string Title { get; set; } = "BILLING STATEMENT";

    public PricingMethod Method { get; set; }
    public bool Inclusive { get; set; }
    public int CutoffsPerMonth { get; set; } = 2;
    public decimal DaysPerMonth { get; set; } = 30;
    public decimal HoursPerDay { get; set; } = 12;
    public decimal RegularHoursPerDay { get; set; } = 8;
    public decimal OvertimeMultiplier { get; set; } = 1;
    public decimal HolidayMultiplier { get; set; } = 1;
    public decimal NightDiffRate { get; set; }

    public AgencyFeeMode AgencyFeeMode { get; set; } = AgencyFeeMode.PercentOfBase;
    public decimal AgencyFeeRate { get; set; }
    public TaxBase VatBase { get; set; } = TaxBase.AgencyFee;
    public decimal VatRate { get; set; } = 0.12m;
    public TaxBase WithholdingBase { get; set; } = TaxBase.AgencyFee;
    public decimal WithholdingRate { get; set; } = 0.02m;
    public RoundingMode Rounding { get; set; }

    /// <summary>JSON array of the packet's sections in print order (type, title, columns, options).</summary>
    public string SectionsJson { get; set; } = "[]";

    /// <summary>JSON array of signature slots (label, agency or client side, default name and title, sections it appears on).</summary>
    public string SignatoriesJson { get; set; } = "[]";

    /// <summary>JSON object of word overrides ("guard" → "personnel", "post" → "station").</summary>
    public string? TerminologyJson { get; set; }

    /// <summary>Key of the built-in preset this format was created from, if any.</summary>
    public string? PresetKey { get; set; }

    public int Version { get; set; } = 1;
    public bool IsActive { get; set; } = true;
    public string UpdatedBy { get; set; } = string.Empty;
}

public enum NumberSeriesPurpose
{
    /// <summary>Sales invoice / billing statement numbers.</summary>
    Invoice = 0,

    /// <summary>The cycle reference shared by every invoice of one billing run.</summary>
    Reference = 1,
}

public enum NumberingMode
{
    /// <summary>The portal takes the next number when the invoice is approved.</summary>
    Auto = 0,

    /// <summary>Staff type the number (e.g. from a BIR-registered pre-printed booklet) before approval.</summary>
    Manual = 1,
}

/// <summary>
/// A numbering series of an agency. <see cref="Pattern"/> tokens: {seq} or {seq:6} (zero-padded), {yyyy}, {yy}, {MM}. A yearly series
/// starts again at 1 each year. Allocation is serialised by the concurrency token, so numbers never repeat.
/// </summary>
public class NumberSeries : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public NumberSeriesPurpose Purpose { get; set; }
    public NumberingMode Mode { get; set; }
    public string Pattern { get; set; } = "{seq}";
    public int NextValue { get; set; } = 1;
    public bool ResetYearly { get; set; }

    /// <summary>The year <see cref="NextValue"/> belongs to, for yearly series.</summary>
    public int? CurrentYear { get; set; }

    public bool IsActive { get; set; } = true;

    [System.ComponentModel.DataAnnotations.ConcurrencyCheck]
    public Guid Version { get; set; } = Guid.NewGuid();
}

/// <summary>
/// One way a client is billed, producing its own invoice each cycle: "Regular posting", "AGWA", "Augmentation", "Special holiday",
/// "K9". A client usually has several; a billing run makes one invoice per active arrangement under one shared reference number.
/// </summary>
public class BillingArrangement : BaseEntity
{
    public Guid ClientId { get; set; }
    public string Name { get; set; } = string.Empty;
    public Guid BillingFormatId { get; set; }

    /// <summary>Only time logs of this site count; null = every site of the client.</summary>
    public Guid? SiteId { get; set; }

    /// <summary>Printed under the client's name ("AGWA"), for arrangements that bill part of a site.</summary>
    public string? ScopeLabel { get; set; }

    /// <summary>Overrides the format's heading ("AUGMENTATION - BILLING SUMMARY").</summary>
    public string? DocumentTitle { get; set; }

    /// <summary>Invoice-number series; null = the agency's default invoice series.</summary>
    public Guid? NumberSeriesId { get; set; }

    /// <summary>JSON array of signature-slot overrides by label (the client's own signers' names and titles).</summary>
    public string? SignatoryOverridesJson { get; set; }

    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public List<ArrangementGroup> Groups { get; set; } = [];
}

/// <summary>
/// A priced group of an arrangement: one line of the billing summary ("Day Shift - 12 hrs", "Detachment Comm. - Day Shift", a store).
/// Time logs are matched to it by site, shift and post; empty filters match everything in the arrangement's scope.
/// </summary>
public class ArrangementGroup : BaseEntity
{
    public Guid ArrangementId { get; set; }
    public int SortOrder { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public Guid? SiteId { get; set; }
    public Guid? PostId { get; set; }

    /// <summary>Matches the time log's shift name, ignoring case; null = any shift.</summary>
    public string? ShiftName { get; set; }

    public List<ArrangementRate> Rates { get; set; } = [];
}

/// <summary>The contracted headcount and rate of a group from a date. Never edited: a later row replaces it from its effective date.</summary>
public class ArrangementRate : BaseEntity
{
    public Guid GroupId { get; set; }
    public decimal Headcount { get; set; }
    public RateBasis Basis { get; set; }

    /// <summary>The personnel amount, or the all-in amount when the format is inclusive.</summary>
    public decimal Amount { get; set; }

    /// <summary>Fixed agency fee per head per month, for formats that bill a fixed fee.</summary>
    public decimal? AgencyFeeMonthly { get; set; }

    /// <summary>The all-in rate printed on documents ("Contract rate per month"), when it differs from the amount priced.</summary>
    public decimal? DisplayRate { get; set; }

    public DateOnly EffectiveFrom { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
}

/// <summary>One billing cycle of a client: the invoices of its arrangements for a period, sharing one reference number.</summary>
public class BillingRun : BaseEntity
{
    public Guid ClientId { get; set; }
    public DateOnly PeriodFrom { get; set; }
    public DateOnly PeriodTo { get; set; }
    public string ReferenceNo { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public Guid? CreatedByUserId { get; set; }
}

public enum AdjustmentStatus
{
    /// <summary>Waiting for the client's next billing run.</summary>
    Pending = 0,

    /// <summary>Billed on an invoice (<see cref="BillingAdjustment.AppliedInvoiceId"/>).</summary>
    Applied = 1,

    Cancelled = 2,
}

/// <summary>
/// A correction carried into a client's next billing cycle (the usual way late DTR corrections and resolved disputes are settled): a
/// personnel amount, negative to credit, that the next billing run adds to the invoice of its arrangement, where the agency fee and taxes
/// apply as the format says. If that invoice is voided or the line removed, the adjustment waits for the next run again.
/// </summary>
public class BillingAdjustment : BaseEntity
{
    public Guid ClientId { get; set; }

    /// <summary>The arrangement whose next invoice takes it; null = the first arrangement billed in the next run.</summary>
    public Guid? ArrangementId { get; set; }

    public decimal Amount { get; set; }
    public string Description { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public Guid? DisputeId { get; set; }
    public Guid? SourceInvoiceId { get; set; }
    public AdjustmentStatus Status { get; set; }
    public Guid? AppliedInvoiceId { get; set; }

    /// <summary>The invoice line that bills it; removing that line puts the adjustment back in the queue.</summary>
    public Guid? AppliedLineId { get; set; }

    public DateTime? AppliedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
}

public enum AttachmentCategory
{
    Annex = 0,

    /// <summary>The signed or BIR-registered sales invoice itself.</summary>
    OfficialInvoice = 1,

    SignedDtr = 2,
    OvertimeRequest = 3,
    MissedLogForm = 4,
    Other = 5,
}

/// <summary>A supporting file of an invoice (scanned forms, signed DTR, the official invoice). Several per invoice, printed in order after the generated sections.</summary>
public class InvoiceAttachment : BaseEntity
{
    public Guid InvoiceId { get; set; }
    public AttachmentCategory Category { get; set; }
    public string Title { get; set; } = string.Empty;
    public string FileKey { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public int SortOrder { get; set; }
    public bool IncludeInPacket { get; set; } = true;
    public bool VisibleToClient { get; set; } = true;
    public string UploadedBy { get; set; } = string.Empty;
    public DateTime UploadedAt { get; set; }
}
