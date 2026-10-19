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

public sealed class MemoryFileStore : IFileStore
{
    public Dictionary<string, byte[]> Files { get; } = [];

    public async Task SaveAsync(string key, Stream content, string contentType, CancellationToken ct = default)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        Files[key] = buffer.ToArray();
    }

    public Task<Stream?> OpenAsync(string key, CancellationToken ct = default) =>
        Task.FromResult<Stream?>(Files.TryGetValue(key, out var bytes) ? new MemoryStream(bytes) : null);

    public Task<int> DeleteFolderAsync(string folder, CancellationToken ct = default)
    {
        var keys = Files.Keys.Where(k => k.StartsWith(folder.TrimEnd('/') + "/", StringComparison.Ordinal)).ToList();
        foreach (var key in keys) Files.Remove(key);
        return Task.FromResult(keys.Count);
    }
}

/// <summary>A client with billable, client-signed-off time logs, a billing profile and a rate, plus two agency users (a preparer and an approver).</summary>
public class BillingFixture : DtrFixture
{
    public InvoiceService Invoices { get; }
    public PaymentService Payments { get; }
    public BillingProfileService Profiles { get; }
    public MemoryFileStore Files { get; } = new();
    public RecordingLive Live { get; } = new();
    public Actor Preparer { get; }
    public Actor Approver { get; }
    public static readonly byte[] Pdf = "%PDF-1.4\n%fake"u8.ToArray();

    public BillingFixture()
    {
        var clock = TimeProvider.System;
        var opts = Options.Create(new PortalSettings { InvoicePrefix = "INV" });
        var activity = new ActivityRecorder(Db, clock);
        Profiles = new BillingProfileService(Db, activity, clock);
        Invoices = new InvoiceService(Db, Files, new InvoiceMailer(Db, Email, opts, clock), activity, opts, clock, new NotificationService(Db, Live, clock));
        Payments = new PaymentService(Db, Files, activity, opts, clock);
        Preparer = Agency("Preparer", AgencyPermissions.BillingView, AgencyPermissions.BillingManage);
        Approver = Agency("Approver", AgencyPermissions.BillingView, AgencyPermissions.BillingApprove, AgencyPermissions.BillingIssue);
    }

    public Actor Agency(string name, params string[] permissions) =>
        new(AgencyId, null, Guid.NewGuid(), name, true, false, new HashSet<string>(), permissions.ToHashSet());

    public async Task<BillingFixture> SetUpAsync(decimal hourly = 100, bool signedOff = true)
    {
        await SeedAsync();
        await Profiles.SaveAsync(Preparer, Client.Id, new BillingProfileDto(Client.Id, "LGU Cordova", "Cordova, Cebu", "123-456", "ap@lgu.test", 30, BillingCycle.Monthly,
            InvoiceSource.Generated, DeliveryMode.Email, true, true, true, true, 0.12m, 0.02m, 1.25m, 0.10m, 1.00m, "Pay to Bank X"));
        await Profiles.AddRateAsync(Preparer, Client.Id, new RateRequest(null, null, RateUnit.PerHour, hourly, 12, 26, new DateOnly(2026, 1, 1)));
        await Ingest.UpsertDtrAsync(Ctx, [DtrFixture.Row("a"), DtrFixture.Row("b", guard: "g2", day: DtrFixture.Day.AddDays(1))]);
        var period = await Periods.VerifyAsync(AgencyActor, new VerifyPeriodRequest(Client.Id, DtrFixture.Day, DtrFixture.Day.AddDays(1), null));
        if (signedOff)
            await Periods.SignOffAsync(Admin, period.Id);
        return this;
    }

    public GenerateInvoiceRequest Request() => new(Client.Id, DtrFixture.Day, DtrFixture.Day.AddDays(1), null, null);

    /// <summary>Generate, submit, approve (by someone else) and issue an invoice; returns it as issued.</summary>
    public async Task<InvoiceDetailDto> IssuedInvoiceAsync()
    {
        var draft = await Invoices.GenerateAsync(Preparer, Request());
        await Invoices.SubmitAsync(Preparer, draft.Summary.Id);
        await Invoices.ApproveAsync(Approver, draft.Summary.Id);
        return await Invoices.IssueAsync(Approver, draft.Summary.Id);
    }

    public Actor ClientUser(params string[] permissions) =>
        new(AgencyId, Client.Id, Guid.NewGuid(), "Client user", false, false, permissions.ToHashSet());

    public async Task<IngestResult> PushSecondInvoiceAsync(string number = "EXT-1", string externalId = "x1") =>
        await Ingest.UpsertInvoicesAsync(Ctx, [new IngestInvoice(externalId, "c1", number, DtrFixture.Day, DtrFixture.Day.AddDays(30), DtrFixture.Day, DtrFixture.Day.AddDays(14), 1000, 120, null, null, null, null)]);
}

public class BillingCalculatorTests
{
    private static readonly Guid Site = Guid.NewGuid();

    private static ClientBillingProfile Profile() => new() { VatRate = 0.12m, WithholdingRate = 0.02m, OvertimeMultiplier = 1.25m, NightDiffPremium = 0.10m, HolidayPremium = 1m };

    private static ContractRate Rate(decimal amount, RateUnit unit = RateUnit.PerHour, Guid? site = null, string? shift = null, DateOnly? from = null) =>
        new() { Id = Guid.NewGuid(), Amount = amount, Unit = unit, SiteId = site, ShiftName = shift, EffectiveFrom = from ?? new DateOnly(2026, 1, 1), HoursPerDay = 12, DaysPerMonth = 26 };

    private static BillableRecord Rec(decimal reg = 0, decimal ot = 0, decimal nd = 0, decimal hol = 0, string shift = "Day", DateOnly? date = null) =>
        new(Site, "Hall", shift, date ?? new DateOnly(2026, 10, 1), reg, ot, nd, hol);

    [Theory]
    [InlineData(RateUnit.PerHour, 100, 100)]
    [InlineData(RateUnit.PerDay, 1200, 100)]
    [InlineData(RateUnit.PerMonth, 31200, 100)]
    public void Every_rate_unit_has_an_hourly_equivalent(RateUnit unit, decimal amount, decimal hourly) =>
        BillingCalculator.HourlyEquivalent(Rate(amount, unit)).Should().Be(hourly);

    [Fact]
    public void Hours_are_priced_with_the_overtime_night_and_holiday_rules()
    {
        var result = BillingCalculator.Calculate(Profile(), [Rate(100)], [Rec(reg: 10, ot: 2, nd: 4, hol: 8)]);

        result.Lines.Single(l => l.Kind == InvoiceLineKind.Regular).Amount.Should().Be(1000m);
        result.Lines.Single(l => l.Kind == InvoiceLineKind.Overtime).Amount.Should().Be(250m, "2 h x 100 x 1.25");
        result.Lines.Single(l => l.Kind == InvoiceLineKind.NightDiff).Amount.Should().Be(40m, "only the 10% premium on 4 night hours");
        result.Lines.Single(l => l.Kind == InvoiceLineKind.Holiday).Amount.Should().Be(1600m, "8 h x 100 x (1 + 100%)");
        result.Subtotal.Should().Be(2890m);
        result.VatAmount.Should().Be(346.80m);
        result.Total.Should().Be(3236.80m);
        result.WithholdingExpected.Should().Be(57.80m);
    }

    [Fact]
    public void Records_of_the_same_site_and_shift_are_summed_into_one_line()
    {
        var result = BillingCalculator.Calculate(Profile(), [Rate(100)], [Rec(reg: 8), Rec(reg: 4, date: new DateOnly(2026, 10, 2)), Rec(reg: 5, shift: "Night")]);

        result.Lines.Where(l => l.Kind == InvoiceLineKind.Regular).Select(l => l.Quantity).Should().BeEquivalentTo([12m, 5m]);
    }

    [Fact]
    public void The_most_specific_rate_wins_and_old_periods_keep_the_rate_they_had()
    {
        var general = Rate(100);
        var forShift = Rate(130, shift: "Night");
        var forSite = Rate(150, site: Site);
        var forSiteShift = Rate(200, site: Site, shift: "Night");
        var raised = Rate(120, from: new DateOnly(2026, 6, 1));
        var rates = new[] { general, forShift, forSite, forSiteShift, raised };

        BillingCalculator.ResolveRate(rates, Site, "Night", new DateOnly(2026, 7, 1))!.Amount.Should().Be(200);
        BillingCalculator.ResolveRate(rates, Site, "Day", new DateOnly(2026, 7, 1))!.Amount.Should().Be(150);
        BillingCalculator.ResolveRate(rates, Guid.NewGuid(), "Night", new DateOnly(2026, 7, 1))!.Amount.Should().Be(130);
        BillingCalculator.ResolveRate(rates, Guid.NewGuid(), "Day", new DateOnly(2026, 3, 1))!.Amount.Should().Be(100, "before the raise");
        BillingCalculator.ResolveRate(rates, Guid.NewGuid(), "Day", new DateOnly(2026, 7, 1))!.Amount.Should().Be(120, "after the raise");
        BillingCalculator.ResolveRate([general], Site, "Day", new DateOnly(2025, 12, 31)).Should().BeNull("the rate has not started");
    }

    [Fact]
    public void A_correction_entered_later_for_the_same_start_date_wins()
    {
        var first = Rate(100);
        first.CreatedAt = new DateTime(2026, 1, 1);
        var correction = Rate(110);
        correction.CreatedAt = new DateTime(2026, 1, 2);

        BillingCalculator.ResolveRate([first, correction], Site, "Day", new DateOnly(2026, 5, 1))!.Amount.Should().Be(110);
    }

    [Fact]
    public void Missing_rates_stop_the_invoice_and_name_what_is_uncovered()
    {
        var act = () => BillingCalculator.Calculate(Profile(), [Rate(100, shift: "Day")], [Rec(reg: 8), Rec(reg: 8, shift: "Night")]);

        act.Should().Throw<PortalException>().Which.Message.Should().Contain("Hall / Night").And.NotContain("Hall / Day");
    }
}

public class InvoiceGenerationTests
{
    [Fact]
    public async Task Generated_invoice_is_a_draft_without_a_number_priced_from_the_logs()
    {
        var f = await new BillingFixture().SetUpAsync();

        var invoice = await f.Invoices.GenerateAsync(f.Preparer, f.Request());

        invoice.Summary.Status.Should().Be(InvoiceStatus.Draft);
        invoice.Summary.Number.Should().BeNull("numbers are taken only when an invoice is approved");
        invoice.Subtotal.Should().Be(2200m, "22 regular hours at 100");
        invoice.VatAmount.Should().Be(264m);
        invoice.Summary.Total.Should().Be(2464m);
        invoice.WithholdingExpected.Should().Be(44m);
        invoice.Lines.Should().ContainSingle(l => l.Kind == InvoiceLineKind.Regular && l.Quantity == 22m);
    }

    [Fact]
    public async Task Needs_a_billing_profile_and_verified_signed_off_logs_and_cannot_double_bill()
    {
        var f = await new BillingFixture().SetUpAsync(signedOff: false);
        (await FluentActions.Awaiting(() => f.Invoices.GenerateAsync(f.Preparer, f.Request())).Should().ThrowAsync<PortalException>())
            .Which.Message.Should().Contain("sign-off");

        var period = (await f.Periods.ListAsync(f.AgencyActor, f.Client.Id)).Single();
        await f.Periods.SignOffAsync(f.Admin, period.Id);
        await f.Invoices.GenerateAsync(f.Preparer, f.Request());
        (await FluentActions.Awaiting(() => f.Invoices.GenerateAsync(f.Preparer, f.Request())).Should().ThrowAsync<PortalException>())
            .Which.Status.Should().Be(409);
    }

    [Fact]
    public async Task Unverified_logs_block_generation_and_sign_off_can_be_made_optional()
    {
        var f = new BillingFixture();
        await f.SeedAsync();
        await f.Profiles.SaveAsync(f.Preparer, f.Client.Id, new BillingProfileDto(f.Client.Id, "LGU", "", "", "", 30, BillingCycle.Monthly, InvoiceSource.Generated,
            DeliveryMode.Email, true, true, true, false, 0.12m, 0, 1.25m, 0.1m, 1m, null));
        await f.Profiles.AddRateAsync(f.Preparer, f.Client.Id, new RateRequest(null, null, RateUnit.PerHour, 100, 12, 26, new DateOnly(2026, 1, 1)));
        await f.Ingest.UpsertDtrAsync(f.Ctx, [DtrFixture.Row("a")]);

        var request = new GenerateInvoiceRequest(f.Client.Id, DtrFixture.Day, DtrFixture.Day, null, null);
        (await FluentActions.Awaiting(() => f.Invoices.GenerateAsync(f.Preparer, request)).Should().ThrowAsync<PortalException>()).Which.Message.Should().Contain("not verified");

        await f.Periods.VerifyAsync(f.AgencyActor, new VerifyPeriodRequest(f.Client.Id, DtrFixture.Day, DtrFixture.Day, null));
        (await f.Invoices.GenerateAsync(f.Preparer, request)).Summary.Status.Should().Be(InvoiceStatus.Draft);
    }

    [Fact]
    public async Task Billing_actions_need_their_own_permission()
    {
        var f = await new BillingFixture().SetUpAsync();
        var viewer = f.Agency("Viewer", AgencyPermissions.BillingView);

        (await FluentActions.Awaiting(() => f.Invoices.GenerateAsync(viewer, f.Request())).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
        (await FluentActions.Awaiting(() => f.Invoices.ListAsync(f.AgencyActor, new InvoiceQuery(null, null, null))).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
        (await FluentActions.Awaiting(() => f.Invoices.ListAsync(f.Admin, new InvoiceQuery(null, null, null))).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
    }
}

public class InvoiceWorkflowTests
{
    [Fact]
    public async Task Approval_numbers_invoices_in_strict_sequence_and_a_preparer_cannot_approve_their_own()
    {
        var f = await new BillingFixture().SetUpAsync();
        var first = await f.Invoices.GenerateAsync(f.Preparer, f.Request());
        await f.Invoices.SubmitAsync(f.Preparer, first.Summary.Id);

        var selfApprover = f.Agency("Preparer again", AgencyPermissions.BillingApprove) with { UserId = f.Preparer.UserId };
        (await FluentActions.Awaiting(() => f.Invoices.ApproveAsync(selfApprover, first.Summary.Id)).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);

        var approved = await f.Invoices.ApproveAsync(f.Approver, first.Summary.Id);
        approved.Summary.Number.Should().Be($"INV-{LocalClock.Today(TimeProvider.System).Year}-000001");

        // A second invoice (uploaded, so no overlap rule) gets the next generated number only when it is a generated one.
        await f.Invoices.VoidAsync(f.Approver, first.Summary.Id, "Prepared for the wrong period");
        var second = await f.Invoices.GenerateAsync(f.Preparer, f.Request());
        await f.Invoices.SubmitAsync(f.Preparer, second.Summary.Id);
        (await f.Invoices.ApproveAsync(f.Approver, second.Summary.Id)).Summary.Number.Should().EndWith("-000002", "the voided invoice keeps its number, so numbers never repeat");
    }

    [Fact]
    public async Task Approval_freezes_the_dtr_summary_and_locks_the_invoice()
    {
        var f = await new BillingFixture().SetUpAsync();
        var draft = await f.Invoices.GenerateAsync(f.Preparer, f.Request());
        await f.Invoices.SubmitAsync(f.Preparer, draft.Summary.Id);
        var approved = await f.Invoices.ApproveAsync(f.Approver, draft.Summary.Id);

        approved.DtrSummaryRecords.Should().Be(2);
        // Attendance changes after approval do not alter the frozen copy.
        var record = await f.Db.DtrRecords.FirstAsync();
        record.RegularHours = 99;
        await f.Db.SaveChangesAsync();
        var csv = await f.Invoices.DtrSummaryCsvAsync(f.Approver, draft.Summary.Id);
        csv.Should().Contain("Juan Dela Cruz").And.NotContain("99");

        (await FluentActions.Awaiting(() => f.Invoices.AddAdjustmentAsync(f.Preparer, draft.Summary.Id, new AdjustmentRequest("x", 5, "reason"))).Should().ThrowAsync<PortalException>())
            .Which.Status.Should().Be(409);
        await FluentActions.Awaiting(() => f.Invoices.SetDeliveryAsync(f.Preparer, draft.Summary.Id, new DeliveryRequest(DeliveryMode.RecordOnly, false))).Should().NotThrowAsync();
    }

    [Fact]
    public async Task Steps_must_happen_in_order()
    {
        var f = await new BillingFixture().SetUpAsync();
        var draft = await f.Invoices.GenerateAsync(f.Preparer, f.Request());

        (await FluentActions.Awaiting(() => f.Invoices.ApproveAsync(f.Approver, draft.Summary.Id)).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(409);
        (await FluentActions.Awaiting(() => f.Invoices.IssueAsync(f.Approver, draft.Summary.Id)).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(409);
    }

    [Fact]
    public async Task Issuing_sets_the_due_date_from_the_terms_and_emails_the_billing_contacts()
    {
        var f = await new BillingFixture().SetUpAsync();

        var issued = await f.IssuedInvoiceAsync();

        issued.Summary.Status.Should().Be(InvoiceStatus.Issued);
        issued.Summary.DueDate.Should().Be(issued.Summary.InvoiceDate.AddDays(30));
        issued.Deliveries.Should().ContainSingle(d => d.Succeeded && d.ToEmails == "ap@lgu.test");
        f.Email.Sent.Should().ContainSingle(m => m.To == "ap@lgu.test" && m.Body.Contains("2,464.00"));
    }

    [Fact]
    public async Task Record_only_invoices_send_nothing_and_a_missing_email_is_recorded_not_thrown()
    {
        var f = await new BillingFixture().SetUpAsync();
        var draft = await f.Invoices.GenerateAsync(f.Preparer, f.Request());
        await f.Invoices.SetDeliveryAsync(f.Preparer, draft.Summary.Id, new DeliveryRequest(DeliveryMode.RecordOnly, false));
        await f.Invoices.SubmitAsync(f.Preparer, draft.Summary.Id);
        await f.Invoices.ApproveAsync(f.Approver, draft.Summary.Id);
        var issued = await f.Invoices.IssueAsync(f.Approver, draft.Summary.Id);

        issued.Deliveries.Should().BeEmpty();
        f.Email.Sent.Should().BeEmpty();
        (await FluentActions.Awaiting(() => f.Invoices.SetDeliveryAsync(f.Preparer, draft.Summary.Id, new DeliveryRequest(DeliveryMode.Email, true))).Should().ThrowAsync<PortalException>())
            .Which.Status.Should().Be(409, "after issuing, only a resend is possible");
        await FluentActions.Awaiting(() => f.Invoices.ResendAsync(f.Approver, draft.Summary.Id, new SendInvoiceRequest(null))).Should().ThrowAsync<PortalException>();
    }

    [Fact]
    public async Task Resend_goes_to_the_contacts_and_extra_addresses_and_failures_are_recorded()
    {
        var f = await new BillingFixture().SetUpAsync();
        var issued = await f.IssuedInvoiceAsync();

        var again = await f.Invoices.ResendAsync(f.Approver, issued.Summary.Id, new SendInvoiceRequest(["Boss@lgu.test"]));

        again.Deliveries.Should().HaveCount(2);
        again.Deliveries.First().ToEmails.Should().Contain("boss@lgu.test");
        await FluentActions.Awaiting(() => f.Invoices.ResendAsync(f.Approver, issued.Summary.Id, new SendInvoiceRequest(["not-an-email"]))).Should().ThrowAsync<PortalException>();
    }

    [Fact]
    public async Task Void_needs_a_reason_keeps_the_number_and_is_refused_once_money_is_applied()
    {
        var f = await new BillingFixture().SetUpAsync();
        var issued = await f.IssuedInvoiceAsync();
        await FluentActions.Awaiting(() => f.Invoices.VoidAsync(f.Approver, issued.Summary.Id, "x")).Should().ThrowAsync<PortalException>();

        await f.Payments.RecordAsync(f.Preparer, new RecordPaymentRequest(f.Client.Id, DtrFixture.Day, 100, PaymentMethod.BankTransfer, "REF1", null, null, null, null, null,
            [new AllocationRequest(issued.Summary.Id, 100)]));
        (await FluentActions.Awaiting(() => f.Invoices.VoidAsync(f.Approver, issued.Summary.Id, "Wrong client")).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(409);
    }

    [Fact]
    public async Task Voiding_keeps_the_number_on_record()
    {
        var f = await new BillingFixture().SetUpAsync();
        var issued = await f.IssuedInvoiceAsync();

        var voided = await f.Invoices.VoidAsync(f.Approver, issued.Summary.Id, "Issued to the wrong client");

        voided.Summary.Status.Should().Be(InvoiceStatus.Voided);
        voided.Summary.DisplayStatus.Should().Be("Voided");
        voided.Summary.Number.Should().Be(issued.Summary.Number);
        voided.VoidReason.Should().Be("Issued to the wrong client");
    }

    [Fact]
    public async Task Adjustments_need_a_reason_and_change_the_totals()
    {
        var f = await new BillingFixture().SetUpAsync();
        var draft = await f.Invoices.GenerateAsync(f.Preparer, f.Request());

        await FluentActions.Awaiting(() => f.Invoices.AddAdjustmentAsync(f.Preparer, draft.Summary.Id, new AdjustmentRequest("Penalty", -100, ""))).Should().ThrowAsync<PortalException>();
        var adjusted = await f.Invoices.AddAdjustmentAsync(f.Preparer, draft.Summary.Id, new AdjustmentRequest("Penalty for absent guard", -200, "Post unmanned on Oct 1"));

        adjusted.Subtotal.Should().Be(2000m);
        adjusted.VatAmount.Should().Be(240m);
        var line = adjusted.Lines.Single(l => l.Kind == InvoiceLineKind.Adjustment);

        var removed = await f.Invoices.RemoveAdjustmentAsync(f.Preparer, draft.Summary.Id, line.Id);
        removed.Subtotal.Should().Be(2200m);
    }
}

public class UploadedInvoiceTests
{
    private static UploadInvoiceRequest Upload(BillingFixture f, string number = "OR-1001") =>
        new(f.Client.Id, number, DtrFixture.Day, DtrFixture.Day.AddDays(30), DtrFixture.Day, DtrFixture.Day.AddDays(14), 5000, 600, null);

    [Fact]
    public async Task Upload_records_the_accountants_figures_and_goes_through_the_same_review()
    {
        var f = await new BillingFixture().SetUpAsync();

        var invoice = await f.Invoices.UploadAsync(f.Preparer, Upload(f), new UploadedFile("../../evil.pdf", "application/pdf", BillingFixture.Pdf));

        invoice.Summary.Number.Should().Be("OR-1001");
        invoice.Summary.Total.Should().Be(5600m);
        invoice.FileName.Should().Be("evil.pdf", "no path survives in the stored display name");
        f.Files.Files.Keys.Should().ContainSingle().Which.Should().NotContain("evil");
        await f.Invoices.SubmitAsync(f.Preparer, invoice.Summary.Id);
        (await f.Invoices.ApproveAsync(f.Approver, invoice.Summary.Id)).Summary.Number.Should().Be("OR-1001", "an official number is never replaced");
    }

    [Fact]
    public async Task Duplicate_numbers_missing_amounts_and_bad_files_are_refused()
    {
        var f = await new BillingFixture().SetUpAsync();
        await f.Invoices.UploadAsync(f.Preparer, Upload(f), new UploadedFile("a.pdf", "application/pdf", BillingFixture.Pdf));

        (await FluentActions.Awaiting(() => f.Invoices.UploadAsync(f.Preparer, Upload(f), new UploadedFile("a.pdf", "application/pdf", BillingFixture.Pdf))).Should().ThrowAsync<PortalException>())
            .Which.Status.Should().Be(409);
        await FluentActions.Awaiting(() => f.Invoices.UploadAsync(f.Preparer, Upload(f, "OR-2") with { Subtotal = 0 }, new UploadedFile("a.pdf", "application/pdf", BillingFixture.Pdf)))
            .Should().ThrowAsync<PortalException>();
        (await FluentActions.Awaiting(() => f.Invoices.UploadAsync(f.Preparer, Upload(f, "OR-3"), new UploadedFile("a.pdf", "application/pdf", "<html>not a pdf</html>"u8.ToArray())))
            .Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(415);
    }

    [Fact]
    public async Task Replacing_the_file_keeps_the_earlier_version_and_stops_once_approved()
    {
        var f = await new BillingFixture().SetUpAsync();
        var invoice = await f.Invoices.UploadAsync(f.Preparer, Upload(f), new UploadedFile("a.pdf", "application/pdf", BillingFixture.Pdf));

        await f.Invoices.ReplaceFileAsync(f.Preparer, invoice.Summary.Id, new UploadedFile("b.pdf", "application/pdf", BillingFixture.Pdf));

        (await f.Db.InvoiceFileVersions.CountAsync()).Should().Be(1);
        f.Files.Files.Should().HaveCount(2);
        await f.Invoices.SubmitAsync(f.Preparer, invoice.Summary.Id);
        await f.Invoices.ApproveAsync(f.Approver, invoice.Summary.Id);
        (await FluentActions.Awaiting(() => f.Invoices.ReplaceFileAsync(f.Preparer, invoice.Summary.Id, new UploadedFile("c.pdf", "application/pdf", BillingFixture.Pdf)))
            .Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(409);
    }

    [Fact]
    public void File_guard_judges_by_content_not_by_name()
    {
        FileGuard.Validate("%PDF-1.7"u8.ToArray(), 1000).ContentType.Should().Be("application/pdf");
        FileGuard.Validate([0x89, 0x50, 0x4E, 0x47, 0, 0, 0, 0], 1000).Extension.Should().Be(".png");
        FileGuard.Validate([0xFF, 0xD8, 0xFF, 0xE0], 1000).Extension.Should().Be(".jpg");
        FluentActions.Invoking(() => FileGuard.Validate("MZ.exe"u8.ToArray(), 1000)).Should().Throw<PortalException>();
        FluentActions.Invoking(() => FileGuard.Validate(new byte[2000], 1000)).Should().Throw<PortalException>().Which.Status.Should().Be(413);
        FileGuard.DisplayName("C:\\x\\..\\inv\"oice.pdf", "f").Should().Be("invoice.pdf");
    }
}

public class ClientInvoiceVisibilityTests
{
    private const string View = Permissions.InvoicesView;

    [Fact]
    public async Task Clients_see_only_approved_or_issued_invoices_that_were_made_visible()
    {
        var f = await new BillingFixture().SetUpAsync();
        var draft = await f.Invoices.GenerateAsync(f.Preparer, f.Request());
        var user = f.ClientUser(View, Permissions.InvoicesDownload);

        (await f.Invoices.PortalListAsync(user, 1, 50)).Rows.Should().BeEmpty("a draft is never shown");
        (await FluentActions.Awaiting(() => f.Invoices.PortalGetAsync(user, draft.Summary.Id)).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(404);

        await f.Invoices.SetDeliveryAsync(f.Preparer, draft.Summary.Id, new DeliveryRequest(DeliveryMode.Email, false));
        await f.Invoices.SubmitAsync(f.Preparer, draft.Summary.Id);
        await f.Invoices.ApproveAsync(f.Approver, draft.Summary.Id);
        (await f.Invoices.PortalListAsync(user, 1, 50)).Rows.Should().BeEmpty("approved but not shown in the portal");

        await f.Invoices.IssueAsync(f.Approver, draft.Summary.Id);
        (await f.Invoices.PortalListAsync(user, 1, 50)).Rows.Should().BeEmpty();
    }

    [Fact]
    public async Task A_visible_issued_invoice_can_be_read_downloaded_and_its_balance_shown()
    {
        var f = await new BillingFixture().SetUpAsync();
        var issued = await f.IssuedInvoiceAsync();
        var user = f.ClientUser(View, Permissions.InvoicesDownload);

        var page = await f.Invoices.PortalListAsync(user, 1, 50);
        page.Rows.Should().ContainSingle(r => r.Number == issued.Summary.Number && r.DisplayStatus == "Issued");
        var detail = await f.Invoices.PortalGetAsync(user, issued.Summary.Id);
        detail.Deliveries.Should().BeEmpty("delivery logs are for the agency");
        (await f.Invoices.DtrSummaryCsvAsync(user, issued.Summary.Id)).Should().Contain("Juan Dela Cruz");
        (await f.Invoices.PrintableAsync(user, issued.Summary.Id)).Should().Contain("Billing statement").And.Contain("LGU Cordova");
        (await f.Invoices.PortalBalanceAsync(user)).Should().Be(new ClientBalanceDto(2464m, 0, 2464m, 0, 0));
    }

    [Fact]
    public async Task Another_clients_invoice_a_missing_permission_and_a_switched_off_section_are_all_refused()
    {
        var f = await new BillingFixture().SetUpAsync();
        var issued = await f.IssuedInvoiceAsync();

        var other = new Actor(f.AgencyId, Guid.NewGuid(), Guid.NewGuid(), "Other", false, true, new HashSet<string>());
        await FluentActions.Awaiting(() => f.Invoices.PortalGetAsync(other, issued.Summary.Id)).Should().ThrowAsync<PortalException>();

        var noPermission = f.ClientUser();
        (await FluentActions.Awaiting(() => f.Invoices.PortalListAsync(noPermission, 1, 50)).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);

        var user = f.ClientUser(View, Permissions.InvoicesDownload);
        var row = await f.Db.ModuleSwitches.FirstAsync(m => m.ClientId == f.Client.Id && m.Module == PortalModule.Invoicing);
        row.Enabled = false;
        await f.Db.SaveChangesAsync();
        (await FluentActions.Awaiting(() => f.Invoices.PortalListAsync(user, 1, 50)).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
        await FluentActions.Awaiting(() => f.Invoices.OpenFileAsync(user, issued.Summary.Id)).Should().ThrowAsync<PortalException>();
    }

    [Fact]
    public async Task Downloads_follow_the_download_permission()
    {
        var f = await new BillingFixture().SetUpAsync();
        var issued = await f.IssuedInvoiceAsync();
        var viewOnly = f.ClientUser(View);

        (await FluentActions.Awaiting(() => f.Invoices.DtrSummaryCsvAsync(viewOnly, issued.Summary.Id)).Should().ThrowAsync<PortalException>()).Which.Status.Should().Be(403);
    }
}

public class PaymentTests
{
    private static RecordPaymentRequest Pay(BillingFixture f, decimal amount, params AllocationRequest[] allocations) =>
        new(f.Client.Id, DtrFixture.Day, amount, PaymentMethod.BankTransfer, "REF", null, null, null, null, null, allocations);

    [Fact]
    public async Task Partial_then_full_payment_moves_the_status_from_issued_to_partially_paid_to_paid()
    {
        var f = await new BillingFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();

        await f.Payments.RecordAsync(f.Preparer, Pay(f, 1000, new AllocationRequest(invoice.Summary.Id, 1000)));
        var partial = await f.Invoices.GetAsync(f.Preparer, invoice.Summary.Id);
        (partial.Summary.PaymentStatus, partial.Summary.Balance).Should().Be((PaymentStatus.PartiallyPaid, 1464m));
        partial.Summary.DisplayStatus.Should().Be("PartiallyPaid");

        await f.Payments.RecordAsync(f.Preparer, Pay(f, 1464, new AllocationRequest(invoice.Summary.Id, 1464)));
        var paid = await f.Invoices.GetAsync(f.Preparer, invoice.Summary.Id);
        (paid.Summary.PaymentStatus, paid.Summary.Balance, paid.Summary.DisplayStatus).Should().Be((PaymentStatus.Paid, 0m, "Paid"));
        paid.Payments.Should().HaveCount(2);
    }

    [Fact]
    public async Task One_payment_can_settle_several_invoices_and_an_overpayment_stays_as_credit()
    {
        var f = await new BillingFixture().SetUpAsync();
        var first = await f.IssuedInvoiceAsync();
        await f.PushSecondInvoiceAsync();
        var external = await f.Db.Invoices.FirstAsync(i => i.Source == InvoiceSource.External);
        await f.Invoices.SubmitAsync(f.Preparer, external.Id);
        await f.Invoices.ApproveAsync(f.Approver, external.Id);
        await f.Invoices.IssueAsync(f.Approver, external.Id);

        var payment = await f.Payments.RecordAsync(f.Preparer, Pay(f, 5000, new AllocationRequest(first.Summary.Id, 2464), new AllocationRequest(external.Id, 1120)));

        payment.Summary.Allocated.Should().Be(3584m);
        payment.Summary.Unallocated.Should().Be(1416m);
        (await f.Db.Invoices.CountAsync(i => i.PaymentStatus == PaymentStatus.Paid)).Should().Be(2);
        (await PaymentService.CreditAsync(f.Db, f.Client.Id, default)).Should().Be(1416m);
        (await f.Invoices.PortalBalanceAsync(f.ClientUser(Permissions.InvoicesView))).Credit.Should().Be(1416m);
    }

    [Fact]
    public async Task Allocations_cannot_exceed_the_payment_the_balance_or_target_unissued_invoices()
    {
        var f = await new BillingFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        var draft = await f.Invoices.UploadAsync(f.Preparer,
            new UploadInvoiceRequest(f.Client.Id, "OR-9", DtrFixture.Day, DtrFixture.Day.AddDays(5), DtrFixture.Day, DtrFixture.Day, 100, 12, null), new UploadedFile("a.pdf", "application/pdf", BillingFixture.Pdf));

        await FluentActions.Awaiting(() => f.Payments.RecordAsync(f.Preparer, Pay(f, 100, new AllocationRequest(invoice.Summary.Id, 200)))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Payments.RecordAsync(f.Preparer, Pay(f, 9000, new AllocationRequest(invoice.Summary.Id, 3000)))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Payments.RecordAsync(f.Preparer, Pay(f, 100, new AllocationRequest(draft.Summary.Id, 100)))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Payments.RecordAsync(f.Preparer, Pay(f, 0))).Should().ThrowAsync<PortalException>();
        (await f.Db.Payments.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Credit_can_be_applied_to_a_later_invoice()
    {
        var f = await new BillingFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        var payment = await f.Payments.RecordAsync(f.Preparer, Pay(f, 3000, new AllocationRequest(invoice.Summary.Id, 2464)));
        await f.PushSecondInvoiceAsync();
        var external = await f.Db.Invoices.FirstAsync(i => i.Source == InvoiceSource.External);
        await f.Invoices.SubmitAsync(f.Preparer, external.Id);
        await f.Invoices.ApproveAsync(f.Approver, external.Id);
        await f.Invoices.IssueAsync(f.Approver, external.Id);

        await f.Payments.AllocateAsync(f.Preparer, payment.Summary.Id, new AllocatePaymentRequest([new AllocationRequest(external.Id, 536)]));

        (await f.Db.Invoices.FirstAsync(i => i.Id == external.Id)).PaymentStatus.Should().Be(PaymentStatus.PartiallyPaid);
        (await PaymentService.CreditAsync(f.Db, f.Client.Id, default)).Should().Be(0m);
    }

    [Fact]
    public async Task A_post_dated_check_does_not_count_until_it_clears_and_a_bounced_one_is_taken_back()
    {
        var f = await new BillingFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        var future = LocalClock.Today(TimeProvider.System).AddDays(20);

        var check = await f.Payments.RecordAsync(f.Preparer, new RecordPaymentRequest(f.Client.Id, DtrFixture.Day, 2464, PaymentMethod.Check, "CHK", "00123", "Bank X", future, null, null,
            [new AllocationRequest(invoice.Summary.Id, 2464)]));
        check.Summary.CheckStatus.Should().Be(CheckStatus.PostDated);
        (await f.Invoices.GetAsync(f.Preparer, invoice.Summary.Id)).Summary.PaymentStatus.Should().Be(PaymentStatus.Unpaid);

        await f.Payments.SetCheckStatusAsync(f.Preparer, check.Summary.Id, CheckStatus.Cleared);
        (await f.Invoices.GetAsync(f.Preparer, invoice.Summary.Id)).Summary.PaymentStatus.Should().Be(PaymentStatus.Paid);

        await f.Payments.SetCheckStatusAsync(f.Preparer, check.Summary.Id, CheckStatus.Bounced);
        var after = await f.Invoices.GetAsync(f.Preparer, invoice.Summary.Id);
        (after.Summary.PaymentStatus, after.Summary.AmountPaid).Should().Be((PaymentStatus.Unpaid, 0m));
    }

    [Fact]
    public async Task Checks_need_a_number_and_a_date()
    {
        var f = await new BillingFixture().SetUpAsync();
        await FluentActions.Awaiting(() => f.Payments.RecordAsync(f.Preparer, new RecordPaymentRequest(f.Client.Id, DtrFixture.Day, 100, PaymentMethod.Check, "CHK", null, null, null, null, null, null)))
            .Should().ThrowAsync<PortalException>();
    }

    [Fact]
    public async Task Client_proof_waits_for_review_and_confirming_applies_it_to_the_invoice_it_named()
    {
        var f = await new BillingFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        var user = f.ClientUser(Permissions.PaymentsSubmitProof, Permissions.PaymentsView);

        var proof = await f.Payments.SubmitProofAsync(user, new SubmitProofRequest(DtrFixture.Day, 2464, PaymentMethod.BankTransfer, "SLIP-9", invoice.Summary.Id, null),
            new UploadedFile("slip.png", "image/png", [0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4]));
        proof.Status.Should().Be(PaymentRecordStatus.Pending);
        (await f.Invoices.GetAsync(f.Preparer, invoice.Summary.Id)).Summary.PaymentStatus.Should().Be(PaymentStatus.Unpaid, "unconfirmed money is not counted");

        await f.Payments.ConfirmAsync(f.Preparer, proof.Id, new ConfirmPaymentRequest("OR-55", null));

        var paid = await f.Invoices.GetAsync(f.Preparer, invoice.Summary.Id);
        paid.Summary.PaymentStatus.Should().Be(PaymentStatus.Paid);
        (await f.Payments.PortalListAsync(user)).Should().ContainSingle(p => p.Status == PaymentRecordStatus.Confirmed && p.ReceiptNumber == "OR-55");
    }

    [Fact]
    public async Task Rejecting_a_proof_needs_a_reason_and_the_client_sees_it()
    {
        var f = await new BillingFixture().SetUpAsync();
        var user = f.ClientUser(Permissions.PaymentsSubmitProof, Permissions.PaymentsView);
        var proof = await f.Payments.SubmitProofAsync(user, new SubmitProofRequest(DtrFixture.Day, 500, PaymentMethod.Online, "X", null, null), new UploadedFile("s.pdf", "application/pdf", BillingFixture.Pdf));

        await FluentActions.Awaiting(() => f.Payments.RejectAsync(f.Preparer, proof.Id, "")).Should().ThrowAsync<PortalException>();
        await f.Payments.RejectAsync(f.Preparer, proof.Id, "Slip is unreadable");

        (await f.Payments.PortalListAsync(user)).Should().ContainSingle(p => p.Status == PaymentRecordStatus.Rejected && p.RejectReason == "Slip is unreadable");
        await FluentActions.Awaiting(() => f.Payments.ConfirmAsync(f.Preparer, proof.Id, new ConfirmPaymentRequest(null, null))).Should().ThrowAsync<PortalException>();
    }

    [Fact]
    public async Task Clients_cannot_submit_for_other_clients_invoices_or_without_the_permission_or_a_real_file()
    {
        var f = await new BillingFixture().SetUpAsync();
        await f.IssuedInvoiceAsync();
        var user = f.ClientUser(Permissions.PaymentsSubmitProof);
        var file = new UploadedFile("s.pdf", "application/pdf", BillingFixture.Pdf);

        await FluentActions.Awaiting(() => f.Payments.SubmitProofAsync(user, new SubmitProofRequest(DtrFixture.Day, 5, PaymentMethod.Online, "X", Guid.NewGuid(), null), file)).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Payments.SubmitProofAsync(f.ClientUser(), new SubmitProofRequest(DtrFixture.Day, 5, PaymentMethod.Online, "X", null, null), file)).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Payments.SubmitProofAsync(user, new SubmitProofRequest(DtrFixture.Day, 5, PaymentMethod.Online, "X", null, null),
            new UploadedFile("s.pdf", "application/pdf", "nope"u8.ToArray()))).Should().ThrowAsync<PortalException>();
        await FluentActions.Awaiting(() => f.Payments.SubmitProofAsync(f.Agency("A", AgencyPermissions.BillingManage), new SubmitProofRequest(DtrFixture.Day, 5, PaymentMethod.Online, "X", null, null), file))
            .Should().ThrowAsync<PortalException>();
    }

    [Fact]
    public async Task Overdue_is_shown_for_unpaid_issued_invoices_past_their_due_date()
    {
        var f = await new BillingFixture().SetUpAsync();
        var invoice = await f.IssuedInvoiceAsync();
        var row = await f.Db.Invoices.FirstAsync();
        row.DueDate = LocalClock.Today(TimeProvider.System).AddDays(-10);
        await f.Db.SaveChangesAsync();

        var overdue = (await f.Invoices.GetAsync(f.Preparer, invoice.Summary.Id)).Summary;
        (overdue.DisplayStatus, overdue.DaysOverdue).Should().Be(("Overdue", 10));
        (await f.Invoices.PortalBalanceAsync(f.ClientUser(Permissions.InvoicesView))).Overdue.Should().Be(2464m);
    }
}

public class ExternalInvoiceTests
{
    [Fact]
    public async Task Pushing_the_same_invoice_again_updates_it_and_a_number_clash_is_refused()
    {
        var f = await new BillingFixture().SetUpAsync();
        (await f.PushSecondInvoiceAsync()).Accepted.Should().Be(1);
        (await f.PushSecondInvoiceAsync()).Accepted.Should().Be(1);
        (await f.Db.Invoices.CountAsync()).Should().Be(1);

        var clash = await f.PushSecondInvoiceAsync(externalId: "x2");
        clash.Errors.Should().ContainSingle(e => e.Error.Contains("already recorded"));
    }

    [Fact]
    public async Task External_invoices_start_as_drafts_default_to_record_only_and_lock_after_approval()
    {
        var f = await new BillingFixture().SetUpAsync();
        await f.PushSecondInvoiceAsync();
        var invoice = await f.Db.Invoices.Include(i => i.Lines).SingleAsync();
        (invoice.Status, invoice.Delivery, invoice.Source, invoice.Total).Should().Be((InvoiceStatus.Draft, DeliveryMode.RecordOnly, InvoiceSource.External, 1120m));
        invoice.Lines.Should().ContainSingle(l => l.Amount == 1000m);

        await f.Invoices.SubmitAsync(f.Preparer, invoice.Id);
        await f.Invoices.ApproveAsync(f.Approver, invoice.Id);
        (await f.PushSecondInvoiceAsync()).Errors.Should().ContainSingle(e => e.Error.Contains("locked"));
    }

    [Fact]
    public async Task Unknown_clients_and_bad_amounts_are_reported_per_row()
    {
        var f = await new BillingFixture().SetUpAsync();
        var result = await f.Ingest.UpsertInvoicesAsync(f.Ctx,
        [
            new IngestInvoice("a", "nobody", "N1", DtrFixture.Day, DtrFixture.Day, DtrFixture.Day, DtrFixture.Day, 10, 1, null, null, null, null),
            new IngestInvoice("b", "c1", "N2", DtrFixture.Day, DtrFixture.Day, DtrFixture.Day, DtrFixture.Day, 0, 0, null, null, null, null),
            new IngestInvoice("c", "c1", "N3", DtrFixture.Day, DtrFixture.Day, DtrFixture.Day, DtrFixture.Day, 10, 1, null, null, null, null),
        ]);

        (result.Accepted, result.Rejected).Should().Be((1, 2));
    }
}
