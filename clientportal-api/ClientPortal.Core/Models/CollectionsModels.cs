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

public sealed record CreateDisputeRequest(Guid InvoiceId, Guid? InvoiceLineId, decimal Amount, string Reason);
public sealed record CommentRequest(string Body);
public sealed record ResolveDisputeRequest(bool Accept, string Outcome, decimal? CreditSubtotal);

public sealed record DisputeSummaryDto(
    Guid Id, Guid InvoiceId, string InvoiceNumber, Guid ClientId, string ClientName, DisputeStatus Status, decimal DisputedAmount, string Reason, string RaisedBy,
    DateTime CreatedAt, DateTime? ResolvedAt, string? Outcome);

public sealed record DisputeCommentDto(Guid Id, string Author, bool FromAgency, string Body, DateTime At);
public sealed record DisputeDetailDto(DisputeSummaryDto Summary, string? LineDescription, string? ResolvedBy, Guid? MemoId, IReadOnlyList<DisputeCommentDto> Comments);

public sealed record CreateMemoRequest(Guid InvoiceId, MemoKind Kind, decimal Subtotal, string Reason);
public sealed record MemoDto(Guid Id, Guid InvoiceId, MemoKind Kind, string Number, DateOnly MemoDate, decimal Subtotal, decimal VatAmount, decimal Total, string Reason, string CreatedBy);

public sealed record Cert2307Dto(Guid Id, Guid InvoiceId, string InvoiceNumber, decimal AmountWithheld, DateOnly ReceivedDate, string? Reference, string FileName, string UploadedBy);
public sealed record Upload2307Request(Guid InvoiceId, decimal AmountWithheld, DateOnly ReceivedDate, string? Reference);

public sealed record StatementLine(DateOnly Date, string Type, string Reference, decimal Debit, decimal Credit, decimal Balance);
public sealed record StatementDto(Guid ClientId, string ClientName, DateOnly From, DateOnly To, decimal OpeningBalance, IReadOnlyList<StatementLine> Lines, decimal ClosingBalance);

public sealed record HistoryEntry(DateTime At, string? Actor, string Action, string? Detail);
