using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Core.Services;
using ClientPortal.Core.Services.Billing;
using ClientPortal.Domain.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClientPortal.Tests;

/// <summary>The billing fixture plus the collections, dispute, memo, 2307 and statement services.</summary>
public class CollectionsFixture : BillingFixture
{
    public MemoService Memos { get; }
    public DisputeService Disputes { get; }
    public CollectionsService Collections { get; }
    public Withholding2307Service Certificates { get; }
    public StatementService Statements { get; }
    public Actor Accountant { get; }

    public CollectionsFixture()
    {
        var clock = TimeProvider.System;
        var opts = Options.Create(new PortalSettings());
        var activity = new ActivityRecorder(Db, clock);
        Memos = new MemoService(Db, activity, clock);
        Disputes = new DisputeService(Db, Memos, activity, clock);
        Collections = new CollectionsService(Db, Email, opts, activity, clock);
        Certificates = new Withholding2307Service(Db, Files, activity, opts, clock);
        Statements = new StatementService(Db, Email, clock);
        Accountant = Agency("Accountant", AgencyPermissions.BillingView, AgencyPermissions.BillingManage, AgencyPermissions.BillingApprove, AgencyPermissions.BillingIssue);
    }

    public new async Task<CollectionsFixture> SetUpAsync(decimal hourly = 100, bool signedOff = true)
    {
        await base.SetUpAsync(hourly, signedOff);
        return this;
    }

    public Actor ClientWith(params string[] permissions) => ClientUser(permissions);

    public async Task SetDueDateAsync(Guid invoiceId, int daysFromToday)
    {
        var invoice = await Db.Invoices.FirstAsync(i => i.Id == invoiceId);
        invoice.DueDate = LocalClock.Today(TimeProvider.System).AddDays(daysFromToday);
        await Db.SaveChangesAsync();
    }
}

public class MemoTests
{
    [Fact]
    public async Task A_credit_memo_lowers_the_balance_and_is_numbered_in_its_own_sequence()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();

        var memo = await f.Memos.CreateAsync(f.Approver, new CreateMemoRequest(invoice.Summary.Id, MemoKind.Credit, 500, "Guard absent on Oct 1"));

        memo.Number.Should().Be($"CM-{LocalClock.Today(TimeProvider.System).Year}-000001");
        (memo.Subtotal, memo.VatAmount, memo.Total).Should().Be((500m, 60m, 560m));
        var after = await f.Invoices.GetAsync(f.Approver, invoice.Summary.Id);
        (after.Summary.Total, after.Summary.MemoTotal, after.Summary.Balance).Should().Be((2464m, -560m, 1904m));
        after.Memos.Should().ContainSingle(m => m.Number == memo.Number);
    }

    [Fact]
    public async Task A_debit_memo_adds_to_the_balance()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();

        var memo = await f.Memos.CreateAsync(f.Approver, new CreateMemoRequest(invoice.Summary.Id, MemoKind.Debit, 1000, "Extra guard for the fiesta"));

        memo.Number.Should().StartWith("DM-");
        (await f.Invoices.GetAsync(f.Approver, invoice.Summary.Id)).Summary.Balance.Should().Be(2464m + 1120m);
    }

    [Fact]
    public async Task A_credit_cannot_exceed_what_is_owed_and_memos_need_an_issued_invoice_a_reason_and_the_permission()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var draft = await f.Invoices.GenerateAsync(f.Preparer, f.Request());
        await FluentActions.Awaiting(() => f.Memos.CreateAsync(f.Approver, new CreateMemoRequest(draft.Summary.Id, MemoKind.Credit, 10, "x reason"))).Should().ThrowAsync<PortalException>();

        await f.Invoices.SubmitAsync(f.Preparer, draft.Summary.Id);
        await f.Invoices.ApproveAsync(f.Approver, draft.Summary.Id);
        await f.Invoices.IssueAsync(f.Approver, draft.Summary.Id);

        await FluentActions.Awaiting(() => f.Memos.CreateAsync(f.Approver, new CreateMemoRequest(draft.Summary.Id, MemoKind.Credit, 5000, "Too much"))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Memos.CreateAsync(f.Approver, new CreateMemoRequest(draft.Summary.Id, MemoKind.Credit, 10, ""))).Should().ThrowAsync<PortalException>();
        (await FluentActions.Awaiting(() => f.Memos.CreateAsync(f.Preparer, new CreateMemoRequest(draft.Summary.Id, MemoKind.Credit, 10, "Not allowed"))).Should().ThrowAsync<PortalException>())
            .Which.Status.Should().Be(403);
    }

    [Fact]
    public async Task A_credit_for_the_whole_invoice_settles_it_and_payments_respect_the_new_balance()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        await f.Memos.CreateAsync(f.Approver, new CreateMemoRequest(invoice.Summary.Id, MemoKind.Credit, 1000, "Partial credit"));

        // 2464 - 1120 = 1344 still owed: paying 1500 against it is more than it takes.
        await FluentActions.Awaiting(() => f.Payments.RecordAsync(f.Preparer, new RecordPaymentRequest(f.Client.Id, DtrFixture.Day, 1500, PaymentMethod.Cash, "", null, null, null, null, null,
            [new AllocationRequest(invoice.Summary.Id, 1500)]))).Should().ThrowAsync<PortalException>();
        await f.Payments.RecordAsync(f.Preparer, new RecordPaymentRequest(f.Client.Id, DtrFixture.Day, 1344, PaymentMethod.Cash, "", null, null, null, null, null,
            [new AllocationRequest(invoice.Summary.Id, 1344)]));

        var settled = (await f.Invoices.GetAsync(f.Approver, invoice.Summary.Id)).Summary;
        (settled.PaymentStatus, settled.Balance).Should().Be((PaymentStatus.Paid, 0m));
    }

    [Fact]
    public async Task Memo_numbers_are_unique_and_the_activity_trail_records_who_issued_them()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        var first = await f.Memos.CreateAsync(f.Approver, new CreateMemoRequest(invoice.Summary.Id, MemoKind.Credit, 100, "One"));
        var second = await f.Memos.CreateAsync(f.Approver, new CreateMemoRequest(invoice.Summary.Id, MemoKind.Credit, 100, "Two"));

        first.Number.Should().NotBe(second.Number);
        (await f.Certificates.InvoiceHistoryAsync(f.Approver, invoice.Summary.Id)).Should().Contain(h => h.Action == "memo.credit" && h.Actor == "Approver");
    }
}

public class DisputeTests
{
    private static readonly string[] ClientPerms = [Permissions.DisputesView, Permissions.DisputesCreate];

    [Fact]
    public async Task A_client_raises_a_dispute_and_both_sides_can_discuss_it()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        var client = f.ClientWith(ClientPerms);

        var dispute = await f.Disputes.CreateAsync(client, new CreateDisputeRequest(invoice.Summary.Id, invoice.Lines.First().Id, 500, "Guard was not on duty on Oct 1"));
        dispute.Summary.Status.Should().Be(DisputeStatus.Open);
        dispute.LineDescription.Should().NotBeNull();

        await f.Disputes.StartReviewAsync(f.Preparer, dispute.Summary.Id);
        var thread = await f.Disputes.CommentAsync(f.Preparer, dispute.Summary.Id, "Checking the logbook.");
        thread = await f.Disputes.CommentAsync(client, dispute.Summary.Id, "Attached the guard's schedule.");

        thread.Comments.Select(c => c.FromAgency).Should().Equal(true, false);
        (await f.Disputes.ListAsync(client, null, null)).Should().ContainSingle();
    }

    [Fact]
    public async Task Accepting_with_a_credit_creates_the_memo_and_closes_the_dispute()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        var dispute = await f.Disputes.CreateAsync(f.ClientWith(ClientPerms), new CreateDisputeRequest(invoice.Summary.Id, null, 500, "Overbilled hours"));

        var resolved = await f.Disputes.ResolveAsync(f.Approver with { AgencyPermissions = new HashSet<string> { AgencyPermissions.BillingView, AgencyPermissions.BillingManage, AgencyPermissions.BillingApprove } },
            dispute.Summary.Id, new ResolveDisputeRequest(true, "Credited the extra hours.", 500));

        resolved.Summary.Status.Should().Be(DisputeStatus.Resolved);
        resolved.MemoId.Should().NotBeNull();
        (await f.Invoices.GetAsync(f.Approver, invoice.Summary.Id)).Summary.Balance.Should().Be(2464m - 560m);
        await FluentActions.Awaiting(() => f.Disputes.CommentAsync(f.ClientWith(ClientPerms), dispute.Summary.Id, "one more thing")).Should().ThrowAsync<PortalException>();
    }

    [Fact]
    public async Task Issuing_a_credit_needs_the_approval_permission_and_a_decline_needs_an_explanation()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        var dispute = await f.Disputes.CreateAsync(f.ClientWith(ClientPerms), new CreateDisputeRequest(invoice.Summary.Id, null, 500, "Overbilled hours"));

        (await FluentActions.Awaiting(() => f.Disputes.ResolveAsync(f.Preparer, dispute.Summary.Id, new ResolveDisputeRequest(true, "Credited.", 500))).Should().ThrowAsync<PortalException>())
            .Which.Status.Should().Be(403);
        (await f.Db.Memos.CountAsync()).Should().Be(0);
        await FluentActions.Awaiting(() => f.Disputes.ResolveAsync(f.Preparer, dispute.Summary.Id, new ResolveDisputeRequest(false, "", null))).Should().ThrowAsync<PortalException>();

        var declined = await f.Disputes.ResolveAsync(f.Preparer, dispute.Summary.Id, new ResolveDisputeRequest(false, "The logbook shows the guard on duty.", null));
        declined.Summary.Status.Should().Be(DisputeStatus.Declined);
        declined.Comments.Last().Body.Should().StartWith("Declined:");
        (await f.Invoices.GetAsync(f.Approver, invoice.Summary.Id)).Summary.Balance.Should().Be(2464m);
    }

    [Fact]
    public async Task Clients_can_only_dispute_their_own_visible_invoices_with_a_sensible_amount_and_the_right_permissions()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        var client = f.ClientWith(ClientPerms);

        await FluentActions.Awaiting(() => f.Disputes.CreateAsync(client, new CreateDisputeRequest(Guid.NewGuid(), null, 10, "No such invoice"))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Disputes.CreateAsync(client, new CreateDisputeRequest(invoice.Summary.Id, null, 0, "Zero amount here"))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Disputes.CreateAsync(client, new CreateDisputeRequest(invoice.Summary.Id, null, 99999, "More than the invoice"))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Disputes.CreateAsync(client, new CreateDisputeRequest(invoice.Summary.Id, Guid.NewGuid(), 10, "Unknown line here"))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Disputes.CreateAsync(f.ClientWith(Permissions.DisputesView), new CreateDisputeRequest(invoice.Summary.Id, null, 10, "No create permission"))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Disputes.CreateAsync(f.Preparer, new CreateDisputeRequest(invoice.Summary.Id, null, 10, "Agency cannot raise one"))).Should().ThrowAsync<PortalException>();

        var other = new Actor(f.AgencyId, Guid.NewGuid(), Guid.NewGuid(), "Other", false, true, new HashSet<string>());
        await FluentActions.Awaiting(() => f.Disputes.CreateAsync(other, new CreateDisputeRequest(invoice.Summary.Id, null, 10, "Someone else's invoice"))).Should().ThrowAsync<PortalException>();
    }

    [Fact]
    public async Task One_client_cannot_read_anothers_dispute()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        var dispute = await f.Disputes.CreateAsync(f.ClientWith(ClientPerms), new CreateDisputeRequest(invoice.Summary.Id, null, 100, "Something is wrong"));

        var other = new Actor(f.AgencyId, Guid.NewGuid(), Guid.NewGuid(), "Other", false, true, new HashSet<string>());
        await FluentActions.Awaiting(() => f.Disputes.GetAsync(other, dispute.Summary.Id)).Should().ThrowAsync<PortalException>();
    }
}

public class CollectionsTests
{
    [Theory]
    [InlineData(-5, 0)]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(30, 1)]
    [InlineData(31, 2)]
    [InlineData(60, 2)]
    [InlineData(61, 3)]
    [InlineData(90, 3)]
    [InlineData(91, 4)]
    public void Aging_buckets_follow_days_past_due(int days, int bucket) => CollectionsService.Bucket(days).Should().Be(bucket);

    [Fact]
    public async Task Overdue_list_is_most_urgent_first_and_shows_the_disputed_amount_and_last_follow_up()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        await f.SetDueDateAsync(invoice.Summary.Id, -20);
        await f.Disputes.CreateAsync(f.ClientWith(Permissions.DisputesCreate, Permissions.DisputesView), new CreateDisputeRequest(invoice.Summary.Id, null, 300, "Hours look wrong"));
        await f.Collections.AddNoteAsync(f.Preparer, invoice.Summary.Id, new CollectionNoteRequest(CollectionContactKind.Call, "Ms. Reyes", "Promised to pay Friday", LocalClock.Today(TimeProvider.System).AddDays(3)));

        var rows = await f.Collections.OverdueAsync(f.Preparer, null);

        var row = rows.Should().ContainSingle().Subject;
        (row.DaysOverdue, row.Balance, row.Disputed).Should().Be((20, 2464m, 300m));
        row.PromisedDate.Should().Be(LocalClock.Today(TimeProvider.System).AddDays(3));
        (await f.Collections.NotesAsync(f.Preparer, invoice.Summary.Id)).Should().ContainSingle(n => n.Contact == "Ms. Reyes");
    }

    [Fact]
    public async Task Follow_up_notes_need_a_contact_and_a_note_and_the_manage_permission()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();

        await FluentActions.Awaiting(() => f.Collections.AddNoteAsync(f.Preparer, invoice.Summary.Id, new CollectionNoteRequest(CollectionContactKind.Email, "", "x", null))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Collections.AddNoteAsync(f.Agency("V", AgencyPermissions.BillingView), invoice.Summary.Id, new CollectionNoteRequest(CollectionContactKind.Call, "A", "B", null)))
            .Should().ThrowAsync<PortalException>();
    }

    [Fact]
    public async Task Aging_groups_what_is_owed_by_how_late_it_is()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        await f.SetDueDateAsync(invoice.Summary.Id, -45);

        var report = await f.Collections.AgingAsync(f.Preparer, null, null);

        var row = report.Rows.Should().ContainSingle().Subject;
        (row.Days31To60, row.Current, row.Total).Should().Be((2464m, 0m, 2464m));
        report.Totals.Total.Should().Be(2464m);
    }

    [Fact]
    public async Task Dashboard_totals_billed_collected_outstanding_and_overdue_and_counts_pending_work()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        await f.SetDueDateAsync(invoice.Summary.Id, -3);
        await f.Payments.RecordAsync(f.Preparer, new RecordPaymentRequest(f.Client.Id, LocalClock.Today(TimeProvider.System), 1000, PaymentMethod.Cash, "", null, null, null, null, null,
            [new AllocationRequest(invoice.Summary.Id, 1000)]));
        await f.Payments.SubmitProofAsync(f.ClientUser(Permissions.PaymentsSubmitProof), new SubmitProofRequest(LocalClock.Today(TimeProvider.System), 50, PaymentMethod.Online, "X", null, null),
            new UploadedFile("p.pdf", "application/pdf", BillingFixture.Pdf));

        var d = await f.Collections.DashboardAsync(f.Preparer, null, null, null);

        (d.Billed, d.Collected, d.Outstanding, d.Overdue, d.OverdueInvoices, d.PendingProofs).Should().Be((2464m, 1000m, 1464m, 1464m, 1, 1));
    }

    [Fact]
    public async Task Collections_report_totals_by_method_and_ignores_uncleared_checks()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        var today = LocalClock.Today(TimeProvider.System);
        await f.Payments.RecordAsync(f.Preparer, new RecordPaymentRequest(f.Client.Id, today, 1000, PaymentMethod.BankTransfer, "A", null, null, null, null, null, null));
        await f.Payments.RecordAsync(f.Preparer, new RecordPaymentRequest(f.Client.Id, today, 400, PaymentMethod.Cash, "", null, null, null, null, null, null));
        await f.Payments.RecordAsync(f.Preparer, new RecordPaymentRequest(f.Client.Id, today, 700, PaymentMethod.Check, "C", "55", "Bank", today.AddDays(30), null, null, null));
        _ = invoice;

        var report = await f.Collections.CollectionsReportAsync(f.Preparer, null, today.AddDays(-1), today, null, default);

        report.Total.Should().Be(1400m);
        report.ByMethod.Select(m => (m.Method, m.Total)).Should().BeEquivalentTo([(PaymentMethod.BankTransfer, 1000m), (PaymentMethod.Cash, 400m)]);
        (await f.Collections.CollectionsReportAsync(f.Preparer, null, today.AddDays(-1), today, PaymentMethod.Cash, default)).Total.Should().Be(400m);
    }

    [Fact]
    public async Task Billing_summary_gives_billed_and_collected_per_client_and_month()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        var today = LocalClock.Today(TimeProvider.System);
        await f.Payments.RecordAsync(f.Preparer, new RecordPaymentRequest(f.Client.Id, today, 2464, PaymentMethod.Cash, "", null, null, null, null, null, [new AllocationRequest(invoice.Summary.Id, 2464)]));

        var rows = await f.Collections.BillingSummaryAsync(f.Preparer, today.AddDays(-30), today);

        rows.Should().ContainSingle(r => r.Billed == 2464m && r.Collected == 2464m && r.Month == $"{today.Year}-{today.Month:D2}");
    }

    [Fact]
    public async Task Paid_invoices_without_a_full_2307_are_flagged_until_one_is_matched()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        await f.Payments.RecordAsync(f.Preparer, new RecordPaymentRequest(f.Client.Id, DtrFixture.Day, 2464, PaymentMethod.Cash, "", null, null, null, null, null, [new AllocationRequest(invoice.Summary.Id, 2464)]));

        var missing = await f.Collections.Missing2307Async(f.Preparer, null);
        missing.Should().ContainSingle(m => m.Expected == 44m && m.Received == 0m);

        await f.Certificates.UploadAsync(f.Preparer, new Upload2307Request(invoice.Summary.Id, 44, DtrFixture.Day, "Q4"), new UploadedFile("2307.pdf", "application/pdf", BillingFixture.Pdf));
        (await f.Collections.Missing2307Async(f.Preparer, null)).Should().BeEmpty();
        (await f.Certificates.ListAsync(f.Preparer, null, invoice.Summary.Id)).Should().ContainSingle(c => c.AmountWithheld == 44m);
    }

    [Fact]
    public async Task A_2307_needs_a_real_file_an_amount_and_an_invoice_that_is_past_review()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var draft = await f.Invoices.GenerateAsync(f.Preparer, f.Request());
        var pdf = new UploadedFile("2307.pdf", "application/pdf", BillingFixture.Pdf);

        await FluentActions.Awaiting(() => f.Certificates.UploadAsync(f.Preparer, new Upload2307Request(draft.Summary.Id, 10, DtrFixture.Day, null), pdf)).Should().ThrowAsync<PortalException>();
        await f.Invoices.SubmitAsync(f.Preparer, draft.Summary.Id);
        await f.Invoices.ApproveAsync(f.Approver, draft.Summary.Id);
        await FluentActions.Awaiting(() => f.Certificates.UploadAsync(f.Preparer, new Upload2307Request(draft.Summary.Id, 0, DtrFixture.Day, null), pdf)).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Certificates.UploadAsync(f.Preparer, new Upload2307Request(draft.Summary.Id, 10, DtrFixture.Day, null), new UploadedFile("x.pdf", "application/pdf", "nope"u8.ToArray())))
            .Should().ThrowAsync<PortalException>();
    }
}

public class ReminderTests
{
    private static int Today => 0;

    [Fact]
    public async Task A_reminder_goes_out_once_per_step_to_the_billing_contacts()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        f.Email.Sent.Clear();
        await f.SetDueDateAsync(invoice.Summary.Id, 3 + Today);

        // Three days before the due date nothing is due yet (the first step is a week before, which has passed, so it is sent).
        (await f.Collections.RunRemindersAsync()).Should().Be(1);
        f.Email.Sent.Should().ContainSingle(m => m.To == "ap@lgu.test" && m.Body.Contains("2,464.00"));

        (await f.Collections.RunRemindersAsync()).Should().Be(0, "the same step is never sent twice");
        await f.SetDueDateAsync(invoice.Summary.Id, 0);
        (await f.Collections.RunRemindersAsync()).Should().Be(1, "the due-date reminder is the next step");
        (await f.Db.ReminderLogs.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task A_late_system_sends_only_the_latest_step_not_a_pile_of_old_ones()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        f.Email.Sent.Clear();
        await f.SetDueDateAsync(invoice.Summary.Id, -20);

        (await f.Collections.RunRemindersAsync()).Should().Be(1);
        f.Db.ReminderLogs.Single().OffsetDays.Should().Be(15);
    }

    [Fact]
    public async Task Paid_voided_record_only_and_not_yet_due_invoices_get_no_reminder()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        f.Email.Sent.Clear();
        await f.SetDueDateAsync(invoice.Summary.Id, 30);
        (await f.Collections.RunRemindersAsync()).Should().Be(0, "not yet due and the first step is a week before");

        await f.SetDueDateAsync(invoice.Summary.Id, -10);
        await f.Payments.RecordAsync(f.Preparer, new RecordPaymentRequest(f.Client.Id, DtrFixture.Day, 2464, PaymentMethod.Cash, "", null, null, null, null, null, [new AllocationRequest(invoice.Summary.Id, 2464)]));
        (await f.Collections.RunRemindersAsync()).Should().Be(0, "it is paid");

        var row = await f.Db.Invoices.FirstAsync();
        row.Delivery = DeliveryMode.RecordOnly;
        row.AmountPaid = 0;
        row.PaymentStatus = PaymentStatus.Unpaid;
        await f.Db.SaveChangesAsync();
        (await f.Collections.RunRemindersAsync()).Should().Be(0, "the agency follows up record-only invoices itself");
    }

    [Fact]
    public async Task Disputed_amounts_are_held_back_from_the_reminder_and_a_fully_disputed_invoice_is_left_alone()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        await f.SetDueDateAsync(invoice.Summary.Id, -8);
        var client = f.ClientWith(Permissions.DisputesCreate, Permissions.DisputesView);
        var dispute = await f.Disputes.CreateAsync(client, new CreateDisputeRequest(invoice.Summary.Id, null, 464, "Part is wrong"));
        f.Email.Sent.Clear();

        (await f.Collections.RunRemindersAsync()).Should().Be(1);
        f.Email.Sent.Single().Body.Should().Contain("2,000.00").And.Contain("464.00 you disputed");

        await f.Disputes.ResolveAsync(f.Preparer, dispute.Summary.Id, new ResolveDisputeRequest(false, "Hours were correct.", null));
        await f.Disputes.CreateAsync(client, new CreateDisputeRequest(invoice.Summary.Id, null, 2464, "All of it is wrong"));
        await f.SetDueDateAsync(invoice.Summary.Id, -20);
        f.Email.Sent.Clear();
        (await f.Collections.RunRemindersAsync()).Should().Be(0);
    }
}

public class StatementTests
{
    [Fact]
    public async Task Statement_shows_billed_adjusted_and_paid_with_a_running_balance()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        var today = LocalClock.Today(TimeProvider.System);
        await f.Memos.CreateAsync(f.Approver, new CreateMemoRequest(invoice.Summary.Id, MemoKind.Credit, 500, "Absent guard"));
        await f.Payments.RecordAsync(f.Preparer, new RecordPaymentRequest(f.Client.Id, today, 1000, PaymentMethod.Cash, "", null, null, null, "OR-7", null, [new AllocationRequest(invoice.Summary.Id, 1000)]));

        var s = await f.Statements.BuildAsync(f.Preparer, f.Client.Id, today.AddDays(-30), today);

        s.OpeningBalance.Should().Be(0);
        s.Lines.Select(l => (l.Type, l.Debit, l.Credit, l.Balance)).Should().Equal(
            ("Invoice", 2464m, 0m, 2464m), ("Credit memo", 0m, 560m, 1904m), ("Payment", 0m, 1000m, 904m));
        s.ClosingBalance.Should().Be(904m);
        s.Lines.Last().Reference.Should().Contain("OR OR-7");
    }

    [Fact]
    public async Task Opening_balance_carries_what_happened_before_the_period()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        await f.IssuedInvoiceAsync();
        var today = LocalClock.Today(TimeProvider.System);

        var s = await f.Statements.BuildAsync(f.Preparer, f.Client.Id, today.AddDays(1), today.AddDays(30));

        (s.OpeningBalance, s.Lines.Count, s.ClosingBalance).Should().Be((2464m, 0, 2464m));
    }

    [Fact]
    public async Task A_client_statement_leaves_out_invoices_hidden_from_the_portal_and_other_clients_are_refused()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        var today = LocalClock.Today(TimeProvider.System);
        var user = f.ClientWith(Permissions.InvoicesView);

        (await f.Statements.BuildAsync(user, null, today.AddDays(-5), today)).Lines.Should().ContainSingle(l => l.Type == "Invoice");
        var row = await f.Db.Invoices.FirstAsync(i => i.Id == invoice.Summary.Id);
        row.ShowInPortal = false;
        await f.Db.SaveChangesAsync();
        (await f.Statements.BuildAsync(user, null, today.AddDays(-5), today)).Lines.Should().BeEmpty();

        await FluentActions.Awaiting(() => f.Statements.BuildAsync(f.ClientWith(), null, today.AddDays(-5), today)).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Statements.BuildAsync(user, null, today, today.AddDays(-1))).Should().ThrowAsync<PortalException>();
    }

    [Fact]
    public async Task Emailing_a_statement_goes_to_the_billing_contacts_and_needs_the_issue_permission()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        await f.IssuedInvoiceAsync();
        f.Email.Sent.Clear();
        var today = LocalClock.Today(TimeProvider.System);

        (await f.Statements.EmailAsync(f.Approver, f.Client.Id, today.AddDays(-30), today)).Should().Be(1);
        f.Email.Sent.Should().ContainSingle(m => m.To == "ap@lgu.test" && m.Body.Contains("Balance due"));
        (await FluentActions.Awaiting(() => f.Statements.EmailAsync(f.Preparer, f.Client.Id, today.AddDays(-30), today)).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
    }

    [Fact]
    public async Task Statement_html_encodes_names()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        (await f.Db.Clients.FirstAsync()).Name = "<script>alert(1)</script>";
        await f.Db.SaveChangesAsync();
        var today = LocalClock.Today(TimeProvider.System);

        var html = await f.Statements.RenderHtmlAsync(f.Preparer, f.Client.Id, today.AddDays(-1), today);

        html.Should().NotContain("<script>").And.Contain("&lt;script&gt;");
    }
}

public class HistoryTests
{
    [Fact]
    public async Task An_invoices_history_lists_each_step_with_who_did_it()
    {
        var f = await new CollectionsFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();

        var history = await f.Certificates.InvoiceHistoryAsync(f.Preparer, invoice.Summary.Id);

        history.Select(h => (h.Action, h.Actor)).Should().Contain([("invoice.generated", "Preparer"), ("invoice.submitted", "Preparer"), ("invoice.approved", "Approver"), ("invoice.issued", "Approver")]);
        (await FluentActions.Awaiting(() => f.Certificates.InvoiceHistoryAsync(f.AgencyActor, invoice.Summary.Id)).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
    }
}
