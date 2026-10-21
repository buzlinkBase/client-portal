using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Core.Services;
using ClientPortal.Core.Services.Billing;
using ClientPortal.Core.Services.Dtr;
using ClientPortal.Domain.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClientPortal.Tests;

/// <summary>A format fixture with an issued, format-priced invoice (2.75 days x 1,000, 20% fee, VAT on the fee: total 3,366) and the dispute services.</summary>
public class DisputeFixture : FormatFixture
{
    public MemoService Memos { get; }
    public DisputeService Disputes { get; }
    public BillingAdjustmentService Adjustments { get; }
    public Actor Accountant { get; }
    public Actor Customer { get; private set; } = null!;
    public InvoiceDetailDto Invoice { get; private set; } = null!;

    public DisputeFixture()
    {
        var clock = TimeProvider.System;
        var activity = new ActivityRecorder(Db, clock);
        Memos = new MemoService(Db, activity, clock);
        Disputes = new DisputeService(Db, Memos, activity, clock, null, Options.Create(new PortalSettings { DisputeResponseDays = 5 }));
        Adjustments = new BillingAdjustmentService(Db, activity, clock);
        Accountant = Agency("Accountant", AgencyPermissions.BillingView, AgencyPermissions.BillingManage, AgencyPermissions.BillingApprove, AgencyPermissions.BillingIssue);
    }

    public async Task<DisputeFixture> IssuedAsync()
    {
        await SetUpAsync();
        await DailyArrangementAsync();
        var draft = (await Runs.GenerateAsync(Preparer, Run())).Invoices.Single();
        await Invoices.SubmitAsync(Preparer, draft.Id);
        await Invoices.ApproveAsync(Approver, draft.Id);
        Invoice = await Invoices.IssueAsync(Approver, draft.Id);
        Customer = ClientUser(Permissions.DisputesView, Permissions.DisputesCreate, Permissions.InvoicesView, Permissions.InvoicesDownload);
        return this;
    }

    public async Task<DisputeDetailDto> RaiseAsync(Guid? dtrRecordId = null) =>
        await Disputes.CreateAsync(Customer, new CreateDisputeRequest(Invoice.Summary.Id, null, 500, "Guard was not on duty", dtrRecordId));

    /// <summary>Verified, signed-off time logs for a later period (two 11-hour logs), so a second billing run has something to bill.</summary>
    public async Task<BillingRunRequest> NextPeriodAsync()
    {
        var from = DtrFixture.Day.AddDays(5);
        await Ingest.UpsertDtrAsync(Ctx, [DtrFixture.Row("c", day: from), DtrFixture.Row("d", guard: "g2", day: from.AddDays(1))]);
        var period = await Periods.VerifyAsync(AgencyActor, new VerifyPeriodRequest(Client.Id, from, from.AddDays(1), null));
        await Periods.SignOffAsync(Admin, period.Id);
        return new BillingRunRequest(Client.Id, from, from.AddDays(1), null, "35", null);
    }
}

public class DisputeResolutionTests
{
    [Fact]
    public async Task A_client_can_dispute_one_time_log_of_the_invoice()
    {
        var f = await new DisputeFixture().IssuedAsync();
        var logs = await f.Invoices.TimeLogsAsync(f.Customer, f.Invoice.Summary.Id);
        logs.Should().HaveCount(2);

        var dispute = await f.RaiseAsync(logs[0].RecordId);

        dispute.Summary.TimeLogLabel.Should().Be($"Juan Dela Cruz, {DtrFixture.Day:MMM d, yyyy}, Day");
        dispute.Summary.DueBy.Should().Be(LocalClock.Today(TimeProvider.System).AddDays(5));
        dispute.Summary.Overdue.Should().BeFalse();

        var outside = () => f.RaiseAsync(Guid.NewGuid());
        await outside.Should().ThrowAsync<PortalException>().Where(e => e.Status == 404);
    }

    [Fact]
    public async Task An_unanswered_dispute_past_its_response_time_shows_as_overdue()
    {
        var f = await new DisputeFixture().IssuedAsync();
        var dispute = await f.RaiseAsync();
        var row = await f.Db.Disputes.FirstAsync(d => d.Id == dispute.Summary.Id);
        row.DueBy = LocalClock.Today(TimeProvider.System).AddDays(-1);
        await f.Db.SaveChangesAsync();

        var list = await f.Disputes.ListAsync(f.Accountant, f.Client.Id, null);

        list.Single().Overdue.Should().BeTrue();
    }

    [Fact]
    public async Task A_credit_memo_on_a_format_invoice_follows_its_fee_and_vat_rules()
    {
        var f = await new DisputeFixture().IssuedAsync();
        var dispute = await f.RaiseAsync();

        var resolved = await f.Disputes.ResolveAsync(f.Accountant, dispute.Summary.Id,
            new ResolveDisputeRequest(true, "One day credited.", null, DisputeResolution.CreditMemo, 1_000m));

        resolved.Summary.Resolution.Should().Be(DisputeResolution.CreditMemo);
        var memo = await f.Db.Memos.SingleAsync(m => m.Id == resolved.MemoId);
        // 1,000 for personnel + 20% fee = 1,200 before VAT; VAT 12% of the 200 fee only.
        (memo.Subtotal, memo.VatAmount, memo.Total).Should().Be((1_200m, 24m, 1_224m));
        (await f.Invoices.GetAsync(f.Accountant, f.Invoice.Summary.Id)).Summary.Balance.Should().Be(3_366m - 1_224m);
    }

    [Fact]
    public async Task A_debit_memo_needs_approval_rights()
    {
        var f = await new DisputeFixture().IssuedAsync();
        var dispute = await f.RaiseAsync();

        var act = () => f.Disputes.ResolveAsync(f.Preparer, dispute.Summary.Id,
            new ResolveDisputeRequest(true, "Missed hours billed.", null, DisputeResolution.DebitMemo, 100m));

        await act.Should().ThrowAsync<PortalException>().Where(e => e.Status == 403);
    }

    [Fact]
    public async Task A_next_cycle_adjustment_is_billed_on_the_next_run_and_released_if_removed()
    {
        var f = await new DisputeFixture().IssuedAsync();
        var dispute = await f.RaiseAsync();
        var resolved = await f.Disputes.ResolveAsync(f.Preparer, dispute.Summary.Id,
            new ResolveDisputeRequest(true, "Will be credited next cutoff.", null, DisputeResolution.NextCycleAdjustment, -500m));
        resolved.AdjustmentId.Should().NotBeNull();
        (await f.Adjustments.ListAsync(f.Accountant, f.Client.Id, AdjustmentStatus.Pending)).Should().ContainSingle();

        var next = await f.NextPeriodAsync();
        var preview = await f.Runs.PreviewAsync(f.Preparer, next);
        preview.Arrangements.Single().Issues.Should().Contain(i => i.Code == "adjustments");
        var invoice = (await f.Runs.GenerateAsync(f.Preparer, next)).Invoices.Single();

        // 2,750 - 500 = 2,250 personnel; fee 450; VAT 54.
        invoice.Total.Should().Be(2_754m);
        var detail = await f.Invoices.GetAsync(f.Preparer, invoice.Id);
        var line = detail.Lines.Single(l => l.Kind == InvoiceLineKind.Adjustment);
        line.Amount.Should().Be(-500m);
        detail.Lines.Sum(l => l.Amount).Should().Be(detail.Subtotal);
        (await f.Adjustments.ListAsync(f.Accountant, f.Client.Id, AdjustmentStatus.Applied)).Single().AppliedInvoiceId.Should().Be(invoice.Id);

        await f.Invoices.RemoveAdjustmentAsync(f.Preparer, invoice.Id, line.Id);
        (await f.Invoices.GetAsync(f.Preparer, invoice.Id)).Summary.Total.Should().Be(3_366m);
        (await f.Adjustments.ListAsync(f.Accountant, f.Client.Id, AdjustmentStatus.Pending)).Should().ContainSingle();
    }

    [Fact]
    public async Task Voiding_an_invoice_puts_its_carried_adjustments_back_in_the_queue()
    {
        var f = await new DisputeFixture().IssuedAsync();
        await f.Adjustments.CreateAsync(f.Preparer, new CreateBillingAdjustmentRequest(f.Client.Id, null, 300m, "Missed OT Sept 30", "Late DTR correction"));
        var next = await f.NextPeriodAsync();
        var invoice = (await f.Runs.GenerateAsync(f.Preparer, next)).Invoices.Single();
        (await f.Adjustments.ListAsync(f.Accountant, f.Client.Id, AdjustmentStatus.Pending)).Should().BeEmpty();

        await f.Invoices.VoidAsync(f.Approver, invoice.Id, "Wrong period");

        (await f.Adjustments.ListAsync(f.Accountant, f.Client.Id, AdjustmentStatus.Pending)).Should().ContainSingle();
        var again = (await f.Runs.GenerateAsync(f.Preparer, next)).Invoices.Single();
        (await f.Db.Invoices.SingleAsync(i => i.Id == again.Id)).SupersedesInvoiceId.Should().Be(invoice.Id);
        (await f.Adjustments.ListAsync(f.Accountant, f.Client.Id, AdjustmentStatus.Applied)).Single().AppliedInvoiceId.Should().Be(again.Id);
    }

    [Fact]
    public async Task Void_and_rebill_voids_the_invoice_so_the_period_can_be_billed_again()
    {
        var f = await new DisputeFixture().IssuedAsync();
        var dispute = await f.RaiseAsync();

        await f.Disputes.ResolveAsync(f.Accountant, dispute.Summary.Id,
            new ResolveDisputeRequest(true, "Wrong headcount; re-billing.", null, DisputeResolution.VoidAndRebill));

        (await f.Invoices.GetAsync(f.Accountant, f.Invoice.Summary.Id)).Summary.Status.Should().Be(InvoiceStatus.Voided);
        var rebilled = (await f.Runs.GenerateAsync(f.Preparer, f.Run("34"))).Invoices.Single();
        (await f.Db.Invoices.SingleAsync(i => i.Id == rebilled.Id)).SupersedesInvoiceId.Should().Be(f.Invoice.Summary.Id);
    }

    [Fact]
    public async Task Declining_and_the_older_accept_form_still_work()
    {
        var f = await new DisputeFixture().IssuedAsync();
        var first = await f.RaiseAsync();
        var declined = await f.Disputes.ResolveAsync(f.Preparer, first.Summary.Id, new ResolveDisputeRequest(false, "The guard was on post; see the logbook.", null));
        declined.Summary.Status.Should().Be(DisputeStatus.Declined);
        declined.Summary.Resolution.Should().Be(DisputeResolution.Declined);

        var second = await f.RaiseAsync();
        var accepted = await f.Disputes.ResolveAsync(f.Preparer, second.Summary.Id, new ResolveDisputeRequest(true, "Explained on the phone.", null));
        accepted.Summary.Resolution.Should().Be(DisputeResolution.NoChange);
    }
}

public class BillingAdjustmentTests
{
    [Fact]
    public async Task Adjustments_are_validated_and_only_pending_ones_can_be_cancelled()
    {
        var f = await new DisputeFixture().IssuedAsync();

        var zero = () => f.Adjustments.CreateAsync(f.Preparer, new CreateBillingAdjustmentRequest(f.Client.Id, null, 0, "Nothing", "No reason"));
        await zero.Should().ThrowAsync<PortalException>();
        var noReason = () => f.Adjustments.CreateAsync(f.Preparer, new CreateBillingAdjustmentRequest(f.Client.Id, null, 10, "Something", ""));
        await noReason.Should().ThrowAsync<PortalException>();
        var otherArrangement = () => f.Adjustments.CreateAsync(f.Preparer, new CreateBillingAdjustmentRequest(f.Client.Id, Guid.NewGuid(), 10, "Something", "Because"));
        await otherArrangement.Should().ThrowAsync<PortalException>().Where(e => e.Status == 404);

        var adjustment = await f.Adjustments.CreateAsync(f.Preparer, new CreateBillingAdjustmentRequest(f.Client.Id, null, -250.555m, "Credit Oct 3", "Client report"));
        adjustment.Amount.Should().Be(-250.56m);
        (await f.Adjustments.CancelAsync(f.Preparer, adjustment.Id)).Status.Should().Be(AdjustmentStatus.Cancelled);
        var twice = () => f.Adjustments.CancelAsync(f.Preparer, adjustment.Id);
        await twice.Should().ThrowAsync<PortalException>().Where(e => e.Status == 409);
    }
}
