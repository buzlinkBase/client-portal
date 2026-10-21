namespace ClientPortal.Domain.Entities;

public enum BillingCycle
{
    Monthly = 0,
    SemiMonthly = 1,
}

public enum InvoiceSource
{
    /// <summary>Computed by the portal from verified time logs and contract rates.</summary>
    Generated = 0,

    /// <summary>The accountant attached their own invoice file.</summary>
    Uploaded = 1,

    /// <summary>Pushed by another system through the ingestion API.</summary>
    External = 2,
}

public enum DeliveryMode
{
    /// <summary>Emailed to the client's billing contacts.</summary>
    Email = 0,

    /// <summary>Kept for tracking, payments and reports; the portal sends nothing.</summary>
    RecordOnly = 1,
}

/// <summary>How a client is billed: who, how long they have to pay, taxes and the delivery defaults.</summary>
public class ClientBillingProfile : BaseEntity
{
    public Guid ClientId { get; set; }
    public string LegalName { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string Tin { get; set; } = string.Empty;

    /// <summary>Comma-separated billing contact emails.</summary>
    public string BillingEmails { get; set; } = string.Empty;

    public int PaymentTermsDays { get; set; } = 30;
    public BillingCycle Cycle { get; set; }
    public InvoiceSource DefaultSource { get; set; } = InvoiceSource.Generated;
    public DeliveryMode DefaultDelivery { get; set; } = DeliveryMode.Email;
    public bool ShowInPortalByDefault { get; set; } = true;

    /// <summary>Only Approved or Issued invoices may be emailed or shown to the client.</summary>
    public bool ApprovedOnlySending { get; set; } = true;

    public bool AttachDtrSummary { get; set; } = true;

    /// <summary>An invoice can only be generated from time logs the client has signed off.</summary>
    public bool RequireClientSignOff { get; set; } = true;

    /// <summary>Fraction, 0.12 = 12% VAT.</summary>
    public decimal VatRate { get; set; } = 0.12m;

    /// <summary>Expected withholding by the client, as a fraction of the amount before VAT (0.02 = 2% EWT).</summary>
    public decimal WithholdingRate { get; set; }

    /// <summary>Billed regular, overtime, night-differential and holiday hours are all priced from the hourly equivalent of the contract rate.</summary>
    public decimal OvertimeMultiplier { get; set; } = 1.25m;

    public decimal NightDiffPremium { get; set; } = 0.10m;
    public decimal HolidayPremium { get; set; } = 1.00m;
    public string? PaymentInstructions { get; set; }
}

public enum RateUnit
{
    PerHour = 0,
    PerDay = 1,
    PerMonth = 2,
}

/// <summary>
/// The agreed price for guarding a client's site (optionally one shift). Rates are never edited: a new row with a later
/// effective date replaces the old one, so an old period is always billed at the rate that applied then.
/// </summary>
public class ContractRate : BaseEntity
{
    public Guid ClientId { get; set; }

    /// <summary>Null = every site of the client.</summary>
    public Guid? SiteId { get; set; }

    /// <summary>Null = every shift.</summary>
    public string? ShiftName { get; set; }

    public RateUnit Unit { get; set; }
    public decimal Amount { get; set; }
    public decimal HoursPerDay { get; set; } = 12;
    public decimal DaysPerMonth { get; set; } = 26;
    public DateOnly EffectiveFrom { get; set; }
}

public enum InvoiceStatus
{
    Draft = 0,
    ForReview = 1,
    Approved = 2,
    Issued = 3,
    Voided = 4,
}

public enum PaymentStatus
{
    Unpaid = 0,
    PartiallyPaid = 1,
    Paid = 2,
}

public class Invoice : BaseEntity
{
    public Guid ClientId { get; set; }

    /// <summary>Null while a generated invoice is a draft: its number is taken from the strict sequence only on approval.</summary>
    public string? Number { get; set; }

    public InvoiceSource Source { get; set; }
    public InvoiceStatus Status { get; set; }
    public PaymentStatus PaymentStatus { get; set; }
    public DeliveryMode Delivery { get; set; }
    public bool ShowInPortal { get; set; }

    public DateOnly PeriodFrom { get; set; }
    public DateOnly PeriodTo { get; set; }
    public Guid? SiteId { get; set; }
    public DateOnly InvoiceDate { get; set; }
    public DateOnly DueDate { get; set; }

    public decimal Subtotal { get; set; }
    public decimal VatAmount { get; set; }
    public decimal Total { get; set; }

    /// <summary>What the client is expected to withhold and certify on BIR Form 2307.</summary>
    public decimal WithholdingExpected { get; set; }

    public decimal AmountPaid { get; set; }

    /// <summary>Net of credit and debit memos (including VAT): credits reduce what is owed, debits add to it. What the client owes is Total + this - AmountPaid.</summary>
    public decimal MemoTotal { get; set; }

    public string? Notes { get; set; }

    public string? FileKey { get; set; }
    public string? FileName { get; set; }
    public string? FileContentType { get; set; }

    /// <summary>For invoices pushed by another system: its name and its own id for the invoice (unique together per agency).</summary>
    public string? ExternalSource { get; set; }

    public string? ExternalId { get; set; }

    public Guid? SupersedesInvoiceId { get; set; }
    public string? VoidReason { get; set; }

    /// <summary>Set for invoices made by a billing run from an arrangement and its billing format.</summary>
    public Guid? BillingRunId { get; set; }

    public Guid? ArrangementId { get; set; }

    /// <summary>The run's cycle reference, shared by every invoice of the run.</summary>
    public string? ReferenceNo { get; set; }

    public int? FormatVersion { get; set; }

    /// <summary>JSON copy of the format and arrangement settings the invoice was priced with, so later edits never change it.</summary>
    public string? FormatSnapshot { get; set; }

    /// <summary>JSON of the pricing input and result (groups, computation lines, fees, taxes), for the statement of account and its recalculation.</summary>
    public string? Computation { get; set; }

    public string CreatedBy { get; set; } = string.Empty;
    public Guid? CreatedByUserId { get; set; }
    public string? SubmittedBy { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? IssuedBy { get; set; }
    public DateTime? IssuedAt { get; set; }
    public string? VoidedBy { get; set; }
    public DateTime? VoidedAt { get; set; }

    public List<InvoiceLine> Lines { get; set; } = [];
}

public enum InvoiceLineKind
{
    Regular = 0,
    Overtime = 1,
    NightDiff = 2,
    Holiday = 3,
    Deduction = 4,
    Adjustment = 5,

    /// <summary>The agency fee of a format-priced invoice (lines then add up to the amount before VAT).</summary>
    AgencyFee = 6,

    /// <summary>A contract amount (headcount x rate per cutoff) or another flat amount of a format-priced invoice.</summary>
    Contract = 7,
}

public class InvoiceLine : BaseEntity
{
    public Guid InvoiceId { get; set; }
    public int SortOrder { get; set; }
    public InvoiceLineKind Kind { get; set; }
    public string Description { get; set; } = string.Empty;
    public Guid? SiteId { get; set; }
    public string? ShiftName { get; set; }

    /// <summary>For format-priced invoices: the arrangement group (billing-summary line) the line belongs to.</summary>
    public string? GroupKey { get; set; }

    public decimal Quantity { get; set; }
    public decimal UnitRate { get; set; }
    public decimal Amount { get; set; }

    /// <summary>Required for manual adjustments.</summary>
    public string? Reason { get; set; }
}

/// <summary>The time-log summary attached to an invoice, saved as it was when the invoice was approved so later edits never change it.</summary>
public class InvoiceDtrSnapshot : BaseEntity
{
    public Guid InvoiceId { get; set; }
    public int RecordCount { get; set; }

    /// <summary>JSON array of rows.</summary>
    public string Content { get; set; } = "[]";
}

/// <summary>Earlier versions of an uploaded invoice file stay on record when it is replaced.</summary>
public class InvoiceFileVersion : BaseEntity
{
    public Guid InvoiceId { get; set; }
    public string FileKey { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string ReplacedBy { get; set; } = string.Empty;
    public DateTime ReplacedAt { get; set; }
}

public class InvoiceDelivery : BaseEntity
{
    public Guid InvoiceId { get; set; }
    public string ToEmails { get; set; } = string.Empty;
    public bool Succeeded { get; set; }
    public string? Error { get; set; }
    public DateTime At { get; set; }
    public string SentBy { get; set; } = string.Empty;
}

/// <summary>Next free number of a numbering series. Allocation is serialised by the concurrency token, so numbers never repeat.</summary>
public class InvoiceSequence : BaseEntity
{
    public string Prefix { get; set; } = "INV";
    public int Year { get; set; }
    public int NextValue { get; set; } = 1;

    [System.ComponentModel.DataAnnotations.ConcurrencyCheck]
    public Guid Version { get; set; } = Guid.NewGuid();
}

public enum PaymentMethod
{
    BankTransfer = 0,
    Check = 1,
    Cash = 2,
    Online = 3,
}

public enum PaymentRecordStatus
{
    /// <summary>Submitted by the client with a proof; waiting for finance.</summary>
    Pending = 0,
    Confirmed = 1,
    Rejected = 2,
}

public enum CheckStatus
{
    None = 0,
    PostDated = 1,
    Cleared = 2,
    Bounced = 3,
}

public class Payment : BaseEntity
{
    public Guid ClientId { get; set; }
    public DateOnly PaymentDate { get; set; }
    public decimal Amount { get; set; }
    public PaymentMethod Method { get; set; }
    public string Reference { get; set; } = string.Empty;
    public PaymentRecordStatus Status { get; set; }
    public bool SubmittedByClient { get; set; }
    public string SubmittedBy { get; set; } = string.Empty;
    public Guid? ClaimedInvoiceId { get; set; }

    public string? ProofKey { get; set; }
    public string? ProofFileName { get; set; }
    public string? ProofContentType { get; set; }

    public string? CheckNumber { get; set; }
    public string? CheckBank { get; set; }
    public DateOnly? CheckDate { get; set; }
    public CheckStatus CheckStatus { get; set; }

    /// <summary>Official receipt number issued from the agency's own registered system.</summary>
    public string? ReceiptNumber { get; set; }

    public string? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? RejectReason { get; set; }
    public string? Notes { get; set; }
}

public class PaymentAllocation : BaseEntity
{
    public Guid PaymentId { get; set; }
    public Guid InvoiceId { get; set; }
    public decimal Amount { get; set; }
}

public enum CollectionContactKind
{
    Call = 0,
    Email = 1,
    Visit = 2,
    Other = 3,
}

/// <summary>A follow-up on an unpaid invoice: who was contacted, what was said, and when the client promised to pay.</summary>
public class CollectionNote : BaseEntity
{
    public Guid ClientId { get; set; }
    public Guid InvoiceId { get; set; }
    public CollectionContactKind Kind { get; set; }
    public string Contact { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public DateOnly? PromisedDate { get; set; }
    public DateTime At { get; set; }
    public string By { get; set; } = string.Empty;
}

/// <summary>Remembers which reminder went out for which invoice, so a reminder is never sent twice.</summary>
public class ReminderLog : BaseEntity
{
    public Guid InvoiceId { get; set; }

    /// <summary>Days relative to the due date: -7 is a week before, 0 is the day, 15 is fifteen days overdue.</summary>
    public int OffsetDays { get; set; }

    public DateTime SentAt { get; set; }
    public bool Succeeded { get; set; }
    public string? Error { get; set; }
}

public enum DisputeStatus
{
    Open = 0,
    UnderReview = 1,
    Resolved = 2,
    Declined = 3,
}

/// <summary>A client's objection to part of an invoice. While one is open, the disputed amount is held back from payment reminders.</summary>
/// <summary>What the agency did about a dispute.</summary>
public enum DisputeResolution
{
    Declined = 0,

    /// <summary>Accepted, but nothing to change in money (explained, or already corrected).</summary>
    NoChange = 1,

    CreditMemo = 2,
    DebitMemo = 3,

    /// <summary>The correction is billed (or credited) in the client's next billing cycle.</summary>
    NextCycleAdjustment = 4,

    /// <summary>The invoice is voided, to be prepared again (the new one records that it replaces it).</summary>
    VoidAndRebill = 5,
}

public class Dispute : BaseEntity
{
    public Guid ClientId { get; set; }
    public Guid InvoiceId { get; set; }
    public Guid? InvoiceLineId { get; set; }

    /// <summary>A disputed time log (one guard on one day), when the dispute is about attendance.</summary>
    public Guid? DtrRecordId { get; set; }

    /// <summary>The disputed time log as the client saw it ("Juan Dela Cruz, Oct 1, Day shift"), kept for the record.</summary>
    public string? TimeLogLabel { get; set; }

    /// <summary>The agency's answer is due by this day (response time from the date it was raised).</summary>
    public DateOnly DueBy { get; set; }

    public DisputeResolution? Resolution { get; set; }

    /// <summary>The next-cycle adjustment the resolution created.</summary>
    public Guid? AdjustmentId { get; set; }
    public decimal DisputedAmount { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DisputeStatus Status { get; set; }
    public string RaisedBy { get; set; } = string.Empty;
    public Guid? RaisedByUserId { get; set; }
    public string? Outcome { get; set; }
    public Guid? MemoId { get; set; }
    public string? ResolvedBy { get; set; }
    public DateTime? ResolvedAt { get; set; }
}

public class DisputeComment : BaseEntity
{
    public Guid DisputeId { get; set; }
    public string Author { get; set; } = string.Empty;
    public bool FromAgency { get; set; }
    public string Body { get; set; } = string.Empty;
    public DateTime At { get; set; }
}

public enum MemoKind
{
    Credit = 0,
    Debit = 1,
}

/// <summary>A credit memo reduces what a client owes on an invoice; a debit memo adds to it. Both are numbered and never deleted.</summary>
public class Memo : BaseEntity
{
    public Guid ClientId { get; set; }
    public Guid InvoiceId { get; set; }
    public MemoKind Kind { get; set; }
    public string Number { get; set; } = string.Empty;
    public DateOnly MemoDate { get; set; }
    public decimal Subtotal { get; set; }
    public decimal VatAmount { get; set; }

    /// <summary>Subtotal + VAT, always positive; the kind says which way it moves the balance.</summary>
    public decimal Total { get; set; }

    public string Reason { get; set; } = string.Empty;
    public Guid? DisputeId { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
}

/// <summary>BIR Form 2307: the certificate a client gives for tax it withheld from a payment.</summary>
public class Withholding2307 : BaseEntity
{
    public Guid ClientId { get; set; }
    public Guid InvoiceId { get; set; }
    public decimal AmountWithheld { get; set; }
    public DateOnly ReceivedDate { get; set; }
    public string? Reference { get; set; }
    public string FileKey { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string FileContentType { get; set; } = string.Empty;
    public string UploadedBy { get; set; } = string.Empty;
}
