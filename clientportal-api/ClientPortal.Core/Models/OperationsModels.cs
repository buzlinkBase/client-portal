using ClientPortal.Domain.Entities;

namespace ClientPortal.Core.Models;

// ---- guard document vault ----
public sealed record GuardDocumentDto(
    Guid Id, Guid GuardId, string GuardName, Guid ClientId, GuardDocumentKind Kind, string Title, string? Number, DateOnly? IssuedOn, DateOnly? ExpiresOn,
    string Status, int? DaysToExpiry, string FileName, string UploadedBy);

public sealed record GuardVaultRow(Guid GuardId, string Code, string Name, Guid ClientId, int Documents, DateOnly? NextExpiry, int Expired, int ExpiringSoon);
public sealed record UploadGuardDocumentRequest(Guid GuardId, GuardDocumentKind Kind, string Title, string? Number, DateOnly? IssuedOn, DateOnly? ExpiresOn);

// ---- notices ----
public sealed record NoticeRequest(Guid? ClientId, string Title, string Body, bool Pinned, DateTime? PublishAt, DateTime? ExpiresAt);
public sealed record NoticeDto(Guid Id, Guid? ClientId, string Title, string Body, bool Pinned, DateTime PublishAt, DateTime? ExpiresAt, string CreatedBy, string State);

// ---- ratings ----
public sealed record SubmitRatingRequest(Guid? SiteId, Guid? GuardId, int Stars, string? Comment);
public sealed record RatingDto(Guid Id, Guid? SiteId, Guid? GuardId, string TargetName, string Period, int Stars, string? Comment);
public sealed record ScoreMonth(string Period, decimal Average, int Count);
public sealed record ScorecardRow(string Kind, Guid TargetId, string Name, string ClientName, decimal Average, int Count, IReadOnlyList<ScoreMonth> Months);
public sealed record ScoreComment(string Kind, string Target, string ClientName, int Stars, string Comment, string By, string Period);
public sealed record Scorecard(IReadOnlyList<ScorecardRow> Rows, IReadOnlyList<ScoreComment> Comments);

// ---- manpower requests ----
public sealed record CreateManpowerRequest(
    ManpowerRequestKind Kind, Guid SiteId, DateOnly FromDate, DateOnly ToDate, TimeOnly? StartTime, TimeOnly? EndTime, int GuardsNeeded, bool Permanent, string Reason, string? Details);

public sealed record DecideManpowerRequest(bool Approve, string? Note);

public sealed record ManpowerRequestDto(
    Guid Id, Guid ClientId, string ClientName, Guid SiteId, string SiteName, ManpowerRequestKind Kind, DateOnly FromDate, DateOnly ToDate, TimeOnly? StartTime,
    TimeOnly? EndTime, int GuardsNeeded, bool Permanent, string Reason, string? Details, ManpowerRequestStatus Status, string RaisedBy, DateTime CreatedAt,
    string? DecisionNote, string? DecidedBy, DateTime? DecidedAt, DateTime? DispatchedAt);

/// <summary>What the scheduling system needs to act on an approved request: the site as it knows it, not as the portal does.</summary>
public sealed record DispatchRequestDto(
    Guid Id, string? SiteExternalId, string SiteName, string? ClientExternalId, ManpowerRequestKind Kind, DateOnly FromDate, DateOnly ToDate, TimeOnly? StartTime, TimeOnly? EndTime,
    int GuardsNeeded, bool Permanent, string Reason, string? Details);

/// <summary>An uploaded file as the controller read it from the request.</summary>
public sealed record UploadedFile(string FileName, string ContentType, byte[] Content);
