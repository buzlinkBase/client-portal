using ClientPortal.Core.Services.Billing.Formats;
using ClientPortal.Core.Services.Billing.Pricing;
using ClientPortal.Domain.Entities;

namespace ClientPortal.Core.Models;

// ---- billing formats -------------------------------------------------------------------------------------------------

public sealed record BillingFormatRequest(
    string Name, string? Description, string Title, PricingMethod Method, bool Inclusive, int CutoffsPerMonth, decimal DaysPerMonth, decimal HoursPerDay,
    decimal RegularHoursPerDay, decimal OvertimeMultiplier, decimal HolidayMultiplier, decimal NightDiffRate, AgencyFeeMode AgencyFeeMode, decimal AgencyFeeRate,
    TaxBase VatBase, decimal VatRate, TaxBase WithholdingBase, decimal WithholdingRate, RoundingMode Rounding, IReadOnlyList<SectionConfig> Sections,
    IReadOnlyList<SignatorySlot>? Signatories, IReadOnlyDictionary<string, string>? Terminology);

public sealed record BillingFormatDto(
    Guid Id, string Name, string? Description, string Title, PricingMethod Method, bool Inclusive, int CutoffsPerMonth, decimal DaysPerMonth, decimal HoursPerDay,
    decimal RegularHoursPerDay, decimal OvertimeMultiplier, decimal HolidayMultiplier, decimal NightDiffRate, AgencyFeeMode AgencyFeeMode, decimal AgencyFeeRate,
    TaxBase VatBase, decimal VatRate, TaxBase WithholdingBase, decimal WithholdingRate, RoundingMode Rounding, IReadOnlyList<SectionConfig> Sections,
    IReadOnlyList<SignatorySlot> Signatories, IReadOnlyDictionary<string, string> Terminology, string? PresetKey, bool IsBuiltIn, int Version, bool IsActive, int UsedBy,
    DateTime UpdatedAt, string UpdatedBy);

/// <summary>A format in the list. Built-in formats come with the portal and are read-only; copy one to change it.</summary>
public sealed record BillingFormatSummaryDto(
    Guid Id, string Name, string? Description, PricingMethod Method, int Version, bool IsActive, bool IsBuiltIn, int UsedBy, DateTime UpdatedAt);

public sealed record FormatCatalogDto(IReadOnlyList<SectionType> Sections);

public sealed record CloneFormatRequest(string Name);

public sealed record ActiveFlagRequest(bool Active);

// ---- number series ---------------------------------------------------------------------------------------------------

public sealed record NumberSeriesRequest(string Name, NumberSeriesPurpose Purpose, NumberingMode Mode, string Pattern, int NextValue, bool ResetYearly, bool IsActive);

public sealed record NumberSeriesDto(
    Guid Id, string Name, NumberSeriesPurpose Purpose, NumberingMode Mode, string Pattern, int NextValue, bool ResetYearly, bool IsActive, string NextPreview);

// ---- arrangements ----------------------------------------------------------------------------------------------------

public sealed record ArrangementGroupRequest(Guid? Id, string Code, string Label, Guid? SiteId, Guid? PostId, string? ShiftName);

public sealed record ArrangementRequest(
    string Name, Guid BillingFormatId, Guid? SiteId, string? ScopeLabel, string? DocumentTitle, Guid? NumberSeriesId,
    IReadOnlyList<SignatoryOverride>? SignatoryOverrides, int SortOrder, bool IsActive, IReadOnlyList<ArrangementGroupRequest> Groups);

public sealed record PostOptionDto(Guid Id, Guid SiteId, string SiteName, string Code, string Name);

public sealed record ArrangementRateRequest(decimal Headcount, RateBasis Basis, decimal Amount, decimal? AgencyFeeMonthly, decimal? DisplayRate, DateOnly EffectiveFrom);

public sealed record ArrangementRateDto(
    Guid Id, decimal Headcount, RateBasis Basis, decimal Amount, decimal? AgencyFeeMonthly, decimal? DisplayRate, DateOnly EffectiveFrom, string CreatedBy, DateTime CreatedAt);

public sealed record ArrangementGroupDto(
    Guid Id, int SortOrder, string Code, string Label, Guid? SiteId, string? SiteName, Guid? PostId, string? PostName, string? ShiftName,
    ArrangementRateDto? CurrentRate, IReadOnlyList<ArrangementRateDto> Rates);

public sealed record ArrangementDto(
    Guid Id, Guid ClientId, string Name, Guid BillingFormatId, string FormatName, PricingMethod Method, Guid? SiteId, string? SiteName, string? ScopeLabel,
    string? DocumentTitle, Guid? NumberSeriesId, string? NumberSeriesName, IReadOnlyList<SignatoryOverride> SignatoryOverrides, int SortOrder, bool IsActive,
    IReadOnlyList<ArrangementGroupDto> Groups);

// ---- billing runs ----------------------------------------------------------------------------------------------------

public sealed record BillingRunRequest(Guid ClientId, DateOnly From, DateOnly To, IReadOnlyList<Guid>? ArrangementIds, string? ReferenceNo, string? Notes);

/// <summary>A problem found before generating. Blocking issues stop generation; the others are shown as warnings.</summary>
public sealed record BillingIssue(string Code, string Message, bool Blocking, Guid? ArrangementId = null);

public sealed record ArrangementPreviewDto(
    Guid ArrangementId, string Name, string FormatName, PricingMethod Method, int RecordCount, PricedResult? Result, IReadOnlyList<BillingIssue> Issues);

public sealed record BillingRunPreviewDto(
    Guid ClientId, DateOnly From, DateOnly To, int RecordCount, int UnmatchedRecords, IReadOnlyList<ArrangementPreviewDto> Arrangements,
    IReadOnlyList<BillingIssue> Issues, bool CanGenerate, decimal Total);

public sealed record BillingRunDto(
    Guid Id, Guid ClientId, string ClientName, DateOnly PeriodFrom, DateOnly PeriodTo, string ReferenceNo, string? Notes, string CreatedBy, DateTime CreatedAt,
    IReadOnlyList<InvoiceSummaryDto> Invoices, decimal Total);

// ---- invoice attachments and computation -----------------------------------------------------------------------------

public sealed record AttachmentRequest(AttachmentCategory Category, string Title, int SortOrder, bool IncludeInPacket, bool VisibleToClient);

public sealed record InvoiceAttachmentDto(
    Guid Id, Guid InvoiceId, AttachmentCategory Category, string Title, string FileName, string ContentType, long SizeBytes, int SortOrder,
    bool IncludeInPacket, bool VisibleToClient, string UploadedBy, DateTime UploadedAt);

public sealed record SetNumberRequest(string Number);

public sealed record InvoiceComputationDto(Guid InvoiceId, string? Number, string? ReferenceNo, InvoiceFormatSnapshot Format, PricedResult Result);
