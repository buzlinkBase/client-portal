using ClientPortal.Domain.Entities;

namespace ClientPortal.Core.Models;

public sealed record CollectionNoteRequest(CollectionContactKind Kind, string Contact, string Note, DateOnly? PromisedDate);
public sealed record CollectionNoteDto(Guid Id, Guid InvoiceId, CollectionContactKind Kind, string Contact, string Note, DateOnly? PromisedDate, DateTime At, string By);

public sealed record OverdueRow(
    Guid InvoiceId, string Number, Guid ClientId, string ClientName, DateOnly DueDate, int DaysOverdue, decimal Balance, decimal Disputed,
    DateTime? LastContactAt, DateOnly? PromisedDate);

public sealed record AgingRow(Guid ClientId, string ClientName, decimal Current, decimal Days1To30, decimal Days31To60, decimal Days61To90, decimal Over90, decimal Total);
public sealed record AgingReport(DateOnly AsOf, IReadOnlyList<AgingRow> Rows, AgingRow Totals);

public sealed record DashboardDto(
    DateOnly From, DateOnly To, decimal Billed, decimal Collected, decimal Outstanding, decimal Overdue, int DraftInvoices, int InvoicesAwaitingApproval,
    int PendingProofs, int OpenDisputes, int OverdueInvoices);

public sealed record CollectionRow(Guid PaymentId, DateOnly PaymentDate, Guid ClientId, string ClientName, PaymentMethod Method, string Reference, decimal Amount);
public sealed record MethodTotal(PaymentMethod Method, decimal Total, int Count);
public sealed record CollectionsReport(DateOnly From, DateOnly To, IReadOnlyList<CollectionRow> Rows, IReadOnlyList<MethodTotal> ByMethod, decimal Total);

public sealed record BillingSummaryRow(Guid ClientId, string ClientName, string Month, decimal Billed, decimal Collected);

public sealed record Missing2307Row(Guid InvoiceId, string Number, Guid ClientId, string ClientName, DateOnly InvoiceDate, decimal Expected, decimal Received);

/// <summary><see cref="DtrRecordId"/> names one disputed time log of the invoice (a guard on a day).</summary>
public sealed record CreateDisputeRequest(Guid InvoiceId, Guid? InvoiceLineId, decimal Amount, string Reason, Guid? DtrRecordId = null);
public sealed record CommentRequest(string Body);

/// <summary>
/// How a dispute is closed. Without <see cref="Resolution"/> the older form applies (accept with an optional credit, or decline).
/// <see cref="Amount"/> is the memo amount before VAT, or the personnel amount for invoices priced with a billing format; for a next-cycle
/// adjustment it is signed (negative credits the client). <see cref="ArrangementId"/> picks the arrangement whose next invoice takes it.
/// </summary>
public sealed record ResolveDisputeRequest(
    bool Accept, string Outcome, decimal? CreditSubtotal, DisputeResolution? Resolution = null, decimal? Amount = null, Guid? ArrangementId = null);

public sealed record DisputeSummaryDto(
    Guid Id, Guid InvoiceId, string InvoiceNumber, Guid ClientId, string ClientName, DisputeStatus Status, decimal DisputedAmount, string Reason, string RaisedBy,
    DateTime CreatedAt, DateTime? ResolvedAt, string? Outcome, DateOnly? DueBy = null, bool Overdue = false, int AgeDays = 0,
    DisputeResolution? Resolution = null, string? TimeLogLabel = null);

public sealed record DisputeCommentDto(Guid Id, string Author, bool FromAgency, string Body, DateTime At);
public sealed record DisputeDetailDto(
    DisputeSummaryDto Summary, string? LineDescription, string? ResolvedBy, Guid? MemoId, IReadOnlyList<DisputeCommentDto> Comments, Guid? AdjustmentId = null);

/// <summary>A time log of an invoice as it was billed, for raising a dispute about one guard on one day.</summary>
public sealed record InvoiceTimeLogDto(Guid RecordId, DateOnly Date, string Guard, string Shift, string Site, decimal Regular, decimal Overtime, int LateMinutes);

/// <summary>A correction for the client's next billing cycle: a personnel amount, negative to credit.</summary>
public sealed record CreateBillingAdjustmentRequest(Guid ClientId, Guid? ArrangementId, decimal Amount, string Description, string Reason);

public sealed record BillingAdjustmentDto(
    Guid Id, Guid ClientId, Guid? ArrangementId, string? ArrangementName, decimal Amount, string Description, string Reason, Guid? DisputeId,
    Guid? SourceInvoiceId, AdjustmentStatus Status, Guid? AppliedInvoiceId, string? AppliedInvoiceNumber, DateTime? AppliedAt, string CreatedBy, DateTime CreatedAt);

public sealed record CreateMemoRequest(Guid InvoiceId, MemoKind Kind, decimal Subtotal, string Reason);
public sealed record MemoDto(Guid Id, Guid InvoiceId, MemoKind Kind, string Number, DateOnly MemoDate, decimal Subtotal, decimal VatAmount, decimal Total, string Reason, string CreatedBy);

public sealed record Cert2307Dto(Guid Id, Guid InvoiceId, string InvoiceNumber, decimal AmountWithheld, DateOnly ReceivedDate, string? Reference, string FileName, string UploadedBy);
public sealed record Upload2307Request(Guid InvoiceId, decimal AmountWithheld, DateOnly ReceivedDate, string? Reference);

public sealed record StatementLine(DateOnly Date, string Type, string Reference, decimal Debit, decimal Credit, decimal Balance);
public sealed record StatementDto(Guid ClientId, string ClientName, DateOnly From, DateOnly To, decimal OpeningBalance, IReadOnlyList<StatementLine> Lines, decimal ClosingBalance);

public sealed record HistoryEntry(DateTime At, string? Actor, string Action, string? Detail);
