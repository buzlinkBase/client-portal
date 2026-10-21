using ClientPortal.Domain.Entities;

namespace ClientPortal.Core.Models;

public sealed record BillingProfileDto(
    Guid ClientId, string LegalName, string Address, string Tin, string BillingEmails, int PaymentTermsDays, BillingCycle Cycle,
    InvoiceSource DefaultSource, DeliveryMode DefaultDelivery, bool ShowInPortalByDefault, bool ApprovedOnlySending, bool AttachDtrSummary,
    bool RequireClientSignOff, decimal VatRate, decimal WithholdingRate, decimal OvertimeMultiplier, decimal NightDiffPremium, decimal HolidayPremium,
    string? PaymentInstructions);

public sealed record RateRequest(Guid? SiteId, string? ShiftName, RateUnit Unit, decimal Amount, decimal HoursPerDay, decimal DaysPerMonth, DateOnly EffectiveFrom);
public sealed record RateDto(Guid Id, Guid? SiteId, string? SiteName, string? ShiftName, RateUnit Unit, decimal Amount, decimal HoursPerDay, decimal DaysPerMonth, DateOnly EffectiveFrom, decimal HourlyEquivalent);

public sealed record GenerateInvoiceRequest(Guid? ClientId, DateOnly From, DateOnly To, Guid? SiteId, string? Notes);

public sealed record UploadInvoiceRequest(
    Guid? ClientId, string Number, DateOnly InvoiceDate, DateOnly DueDate, DateOnly PeriodFrom, DateOnly PeriodTo, decimal Subtotal, decimal VatAmount,
    string? Notes);

public sealed record UploadedFile(string FileName, string ContentType, byte[] Content);

public sealed record AdjustmentRequest(string Description, decimal Amount, string Reason);
public sealed record DeliveryRequest(DeliveryMode Mode, bool ShowInPortal);
public sealed record ReasonRequest(string Reason);
public sealed record SendInvoiceRequest(IReadOnlyList<string>? ExtraEmails);

public sealed record InvoiceQuery(Guid? ClientId, InvoiceStatus? Status, string? Search, int Page = 1, int PageSize = 50);

public sealed record InvoiceSummaryDto(
    Guid Id, Guid ClientId, string ClientName, string? Number, InvoiceSource Source, InvoiceStatus Status, PaymentStatus PaymentStatus, string DisplayStatus,
    DeliveryMode Delivery, bool ShowInPortal, DateOnly PeriodFrom, DateOnly PeriodTo, DateOnly InvoiceDate, DateOnly DueDate, decimal Total, decimal MemoTotal,
    decimal AmountPaid, decimal Balance, int DaysOverdue, bool HasFile);

public sealed record InvoiceLineDto(Guid Id, InvoiceLineKind Kind, string Description, string? ShiftName, decimal Quantity, decimal UnitRate, decimal Amount, string? Reason, string? GroupKey);
public sealed record DeliveryDto(Guid Id, string ToEmails, bool Succeeded, string? Error, DateTime At, string SentBy);

public sealed record InvoiceDetailDto(
    InvoiceSummaryDto Summary, decimal Subtotal, decimal VatAmount, decimal WithholdingExpected, string? Notes, string? FileName, string? VoidReason,
    string CreatedBy, string? SubmittedBy, DateTime? SubmittedAt, string? ApprovedBy, DateTime? ApprovedAt, string? IssuedBy, DateTime? IssuedAt, string? VoidedBy, DateTime? VoidedAt,
    int DtrSummaryRecords, IReadOnlyList<InvoiceLineDto> Lines, IReadOnlyList<DeliveryDto> Deliveries, IReadOnlyList<PaymentSummaryDto> Payments,
    IReadOnlyList<MemoDto> Memos, string? ReferenceNo = null, Guid? BillingRunId = null, Guid? ArrangementId = null, string? ArrangementName = null,
    bool ManualNumber = false, int Attachments = 0);

public sealed record InvoicePage(IReadOnlyList<InvoiceSummaryDto> Rows, int Total);

public sealed record AllocationRequest(Guid InvoiceId, decimal Amount);

public sealed record RecordPaymentRequest(
    Guid? ClientId, DateOnly PaymentDate, decimal Amount, PaymentMethod Method, string Reference, string? CheckNumber, string? CheckBank, DateOnly? CheckDate,
    string? ReceiptNumber, string? Notes, IReadOnlyList<AllocationRequest>? Allocations);

public sealed record SubmitProofRequest(DateOnly PaymentDate, decimal Amount, PaymentMethod Method, string Reference, Guid? InvoiceId, string? Notes);
public sealed record ConfirmPaymentRequest(string? ReceiptNumber, IReadOnlyList<AllocationRequest>? Allocations);
public sealed record AllocatePaymentRequest(IReadOnlyList<AllocationRequest> Allocations);
public sealed record CheckStatusRequest(CheckStatus Status);

public sealed record PaymentSummaryDto(
    Guid Id, DateOnly PaymentDate, decimal Amount, PaymentMethod Method, string Reference, PaymentRecordStatus Status, bool SubmittedByClient, CheckStatus CheckStatus,
    string? ReceiptNumber, string? RejectReason, bool HasProof, decimal Allocated, decimal Unallocated, Guid? ClaimedInvoiceId);

public sealed record PaymentDto(PaymentSummaryDto Summary, Guid ClientId, string ClientName, string? CheckNumber, string? CheckBank, DateOnly? CheckDate, string? Notes, string SubmittedBy, string? ReviewedBy);

public sealed record ClientBalanceDto(decimal Billed, decimal Paid, decimal Outstanding, decimal Overdue, decimal Credit);

public sealed record IngestInvoice(
    string ExternalId, string ClientExternalId, string Number, DateOnly InvoiceDate, DateOnly DueDate, DateOnly PeriodFrom, DateOnly PeriodTo, decimal Subtotal,
    decimal VatAmount, DeliveryMode? Delivery, bool? ShowInPortal, string? Notes, IReadOnlyList<IngestInvoiceLine>? Lines);

public sealed record IngestInvoiceLine(string Description, decimal Quantity, decimal UnitRate, decimal Amount);
