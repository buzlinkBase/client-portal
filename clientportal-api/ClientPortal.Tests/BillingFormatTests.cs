using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Core.Services;
using ClientPortal.Core.Services.Billing;
using ClientPortal.Core.Services.Billing.Formats;
using ClientPortal.Core.Services.Billing.Pricing;
using ClientPortal.Domain.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClientPortal.Tests;

/// <summary>A billing fixture plus the format, numbering, arrangement, run and attachment services.</summary>
public class FormatFixture : BillingFixture
{
    public BillingFormatService Formats { get; }
    public NumberSeriesService Series { get; }
    public ArrangementService Arrangements { get; }
    public BillingRunService Runs { get; }
    public InvoiceAttachmentService Attachments { get; }

    public FormatFixture()
    {
        var clock = TimeProvider.System;
        var activity = new ActivityRecorder(Db, clock);
        Formats = new BillingFormatService(Db, activity, clock);
        Series = new NumberSeriesService(Db, activity, clock);
        Arrangements = new ArrangementService(Db, activity, clock);
        Runs = new BillingRunService(Db, BillingEngine.Default, activity, clock);
        Attachments = new InvoiceAttachmentService(Db, Files, activity, Options.Create(new PortalSettings()), clock);
    }

    public DateOnly From => DtrFixture.Day;
    public DateOnly To => DtrFixture.Day.AddDays(1);

    /// <summary>The agency's built-in format of a preset (listing the formats makes the built-ins).</summary>
    public async Task<BillingFormatDto> BuiltInAsync(string presetKey)
    {
        await Formats.ListAsync(Preparer);
        var id = await Db.BillingFormats.Where(f => f.AgencyId == AgencyId && f.PresetKey == presetKey).Select(f => f.Id).SingleAsync();
        return await Formats.GetAsync(Preparer, id);
    }

    /// <summary>An editable copy of a built-in format.</summary>
    public async Task<BillingFormatDto> CustomAsync(string presetKey, string name) =>
        await Formats.CloneAsync(Preparer, (await BuiltInAsync(presetKey)).Id, new CloneFormatRequest(name));

    /// <summary>
    /// A daily-rate arrangement (one line for every shift) at 1,000 a day, 20% agency fee, optionally numbered from a series.
    /// Uses the built-in daily-actual format unless another format is given.
    /// </summary>
    public async Task<ArrangementDto> DailyArrangementAsync(Guid? seriesId = null, string name = "Regular posting", Guid? formatId = null)
    {
        var format = formatId ?? (await BuiltInAsync("daily-actual")).Id;
        var arrangement = await Arrangements.CreateAsync(Preparer, Client.Id,
            new ArrangementRequest(name, format, null, null, null, seriesId, null, 0, true, [new ArrangementGroupRequest(null, "DS", "Day shift", null, null, "Day")]));
        return await Arrangements.AddRateAsync(Preparer, arrangement.Groups[0].Id, new ArrangementRateRequest(2, RateBasis.DailyPerHead, 1_000m, null, null, new DateOnly(2026, 1, 1)));
    }

    public BillingRunRequest Run(string? reference = "34", IReadOnlyList<Guid>? arrangements = null) => new(Client.Id, From, To, arrangements, reference, null);
}

public class BillingFormatServiceTests
{
    [Fact]
    public async Task Every_agency_gets_the_built_in_formats_once()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();

        var first = await f.Formats.ListAsync(f.Preparer);
        var second = await f.Formats.ListAsync(f.Preparer);

        first.Should().HaveCount(FormatPresets.All.Count).And.OnlyContain(x => x.IsBuiltIn && x.IsActive && x.Version == 1);
        first.Select(x => x.Name).Should().BeEquivalentTo(FormatPresets.All.Select(p => p.Name));
        second.Select(x => x.Id).Should().BeEquivalentTo(first.Select(x => x.Id));

        var other = new Actor(Guid.NewGuid(), null, Guid.NewGuid(), "Other agency", true, false, new HashSet<string>(), new HashSet<string> { AgencyPermissions.BillingView });
        var theirs = await f.Formats.ListAsync(other);
        theirs.Should().HaveCount(FormatPresets.All.Count);
        theirs.Select(x => x.Id).Should().NotIntersectWith(first.Select(x => x.Id));
    }

    [Fact]
    public async Task A_built_in_format_carries_its_preset_sections_and_signatories()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();

        var format = await f.BuiltInAsync("contract-deduction");

        format.IsBuiltIn.Should().BeTrue();
        format.Name.Should().Be("Contract rate with deductions");
        format.Method.Should().Be(PricingMethod.ContractDeduction);
        format.AgencyFeeRate.Should().Be(0.17m);
        format.Sections.Select(s => s.Type).Should().Equal(SectionTypes.CoverSummary, SectionTypes.StatementOfAccount, SectionTypes.PayrollSummaryHours,
            SectionTypes.DtrGrid, SectionTypes.UploadedAnnexes);
        format.Signatories.Should().Contain(s => s.Side == SignatorySide.Client);
        format.Version.Should().Be(1);
    }

    [Fact]
    public async Task A_built_in_format_cannot_be_edited_but_its_copy_can()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();
        var builtIn = await f.BuiltInAsync("daily-actual");

        var edit = () => f.Formats.UpdateAsync(f.Preparer, builtIn.Id, Request(builtIn) with { AgencyFeeRate = 0.25m });
        await edit.Should().ThrowAsync<PortalException>().Where(e => e.Status == 409);

        var copy = await f.Formats.CloneAsync(f.Preparer, builtIn.Id, new CloneFormatRequest("Metro day"));
        copy.IsBuiltIn.Should().BeFalse();
        copy.PresetKey.Should().BeNull();
        (await f.Formats.UpdateAsync(f.Preparer, copy.Id, Request(copy) with { AgencyFeeRate = 0.25m })).AgencyFeeRate.Should().Be(0.25m);
        (await f.Formats.GetAsync(f.Preparer, builtIn.Id)).AgencyFeeRate.Should().Be(0.20m);
    }

    [Fact]
    public async Task A_built_in_is_kept_in_line_with_its_preset_but_stays_off_once_switched_off()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();
        var builtIn = await f.BuiltInAsync("daily-actual");
        await f.Formats.SetActiveAsync(f.Preparer, builtIn.Id, false);
        var stored = await f.Db.BillingFormats.SingleAsync(x => x.Id == builtIn.Id);
        stored.AgencyFeeRate = 0.5m;
        stored.Title = "OLD HEADING";
        await f.Db.SaveChangesAsync();

        await f.Formats.ListAsync(f.Preparer);
        var refreshed = await f.Formats.GetAsync(f.Preparer, builtIn.Id);

        refreshed.AgencyFeeRate.Should().Be(0.20m);
        refreshed.Title.Should().Be("STATEMENT OF ACCOUNT");
        refreshed.Version.Should().Be(2);
        refreshed.IsActive.Should().BeFalse();
        (await f.Formats.GetAsync(f.Preparer, builtIn.Id)).Version.Should().Be(2, "an unchanged built-in is not bumped again");
    }

    [Fact]
    public async Task A_custom_format_keeps_its_name_and_extra_copies_of_a_preset_become_custom()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();
        var preset = FormatPresets.Find("daily-actual")!;
        var now = DateTime.UtcNow;
        f.Db.BillingFormats.Add(new BillingFormat { AgencyId = f.AgencyId, Name = "Contract rate with deductions", UpdatedBy = "x", CreatedAt = now });
        var older = preset.ToFormat(f.AgencyId, "Metro day", "x", now.AddDays(-2));
        var newer = preset.ToFormat(f.AgencyId, "Metro night", "x", now.AddDays(-1));
        f.Db.BillingFormats.AddRange(older, newer);
        await f.Db.SaveChangesAsync();

        var formats = await f.Formats.ListAsync(f.Preparer);

        formats.Should().HaveCount(FormatPresets.All.Count + 2);
        formats.Where(x => x.IsBuiltIn).Should().HaveCount(FormatPresets.All.Count);
        formats.Single(x => x.Id == older.Id).IsBuiltIn.Should().BeTrue("the oldest copy of a preset stays the built-in");
        formats.Single(x => x.Id == newer.Id).IsBuiltIn.Should().BeFalse();
        formats.Should().ContainSingle(x => x.Name == "Contract rate with deductions" && !x.IsBuiltIn);
        formats.Should().ContainSingle(x => x.Name == "Contract rate with deductions (2)" && x.IsBuiltIn);
    }

    [Fact]
    public async Task Saving_a_format_bumps_its_version_and_validates_sections()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();
        var format = await f.CustomAsync("daily-actual", "Metro day");
        var request = Request(format) with { Sections = [new SectionConfig(SectionTypes.AttendanceSummary, Columns: ["name", "days", "amount"], FillerRows: 3)] };

        var saved = await f.Formats.UpdateAsync(f.Preparer, format.Id, request);

        saved.Version.Should().Be(2);
        saved.Sections.Single().Columns.Should().Equal("name", "days", "amount");

        var badType = () => f.Formats.UpdateAsync(f.Preparer, format.Id, request with { Sections = [new SectionConfig("letterhead")] });
        await badType.Should().ThrowAsync<PortalException>().WithMessage("*Unknown section type*");
        var badColumn = () => f.Formats.UpdateAsync(f.Preparer, format.Id, request with { Sections = [new SectionConfig(SectionTypes.AttendanceSummary, Columns: ["salary"])] });
        await badColumn.Should().ThrowAsync<PortalException>().WithMessage("*unknown column*");
        var noSections = () => f.Formats.UpdateAsync(f.Preparer, format.Id, request with { Sections = [] });
        await noSections.Should().ThrowAsync<PortalException>();
    }

    [Fact]
    public async Task Duplicate_signature_labels_are_refused()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();
        var format = await f.CustomAsync("daily-actual", "Metro day");

        var act = () => f.Formats.UpdateAsync(f.Preparer, format.Id,
            Request(format) with { Signatories = [new SignatorySlot("Prepared by", SignatorySide.Agency), new SignatorySlot("prepared BY", SignatorySide.Client)] });

        await act.Should().ThrowAsync<PortalException>().WithMessage("*same label*");
    }

    [Fact]
    public async Task A_format_in_use_cannot_be_switched_off_and_a_clone_is_independent()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();
        var arrangement = await f.DailyArrangementAsync();

        var off = () => f.Formats.SetActiveAsync(f.Preparer, arrangement.BillingFormatId, false);
        await off.Should().ThrowAsync<PortalException>().WithMessage("*Active arrangements*");

        var clone = await f.Formats.CloneAsync(f.Preparer, arrangement.BillingFormatId, new CloneFormatRequest("Metro copy"));
        clone.Id.Should().NotBe(arrangement.BillingFormatId);
        clone.IsBuiltIn.Should().BeFalse();
        clone.UsedBy.Should().Be(0);
        (await f.Formats.SetActiveAsync(f.Preparer, clone.Id, false)).IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task Viewers_cannot_change_formats()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();
        var viewer = f.Agency("Viewer", AgencyPermissions.BillingView);
        var builtIn = await f.BuiltInAsync("daily-actual");

        var act = () => f.Formats.CloneAsync(viewer, builtIn.Id, new CloneFormatRequest("Mine"));

        await act.Should().ThrowAsync<PortalException>().Where(e => e.Status == 403);
    }

    [Fact]
    public async Task Posts_are_listed_with_their_site_for_billing_lines()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();

        var posts = await f.Arrangements.ListPostsAsync(f.Preparer, f.Client.Id);

        posts.Select(p => $"{p.SiteName} / {p.Name}").Should().Equal("City Hall / Main gate", "Pier / Dock");
    }

    public static BillingFormatRequest Request(BillingFormatDto d) => new(
        d.Name, d.Description, d.Title, d.Method, d.Inclusive, d.CutoffsPerMonth, d.DaysPerMonth, d.HoursPerDay, d.RegularHoursPerDay, d.OvertimeMultiplier,
        d.HolidayMultiplier, d.NightDiffRate, d.AgencyFeeMode, d.AgencyFeeRate, d.VatBase, d.VatRate, d.WithholdingBase, d.WithholdingRate, d.Rounding, d.Sections,
        d.Signatories, d.Terminology);
}

public class NumberPatternTests
{
    [Theory]
    [InlineData("{seq}", 1461, "1461")]
    [InlineData("SI-{seq:6}", 42, "SI-000042")]
    [InlineData("INV-{yyyy}{MM}-{seq:4}", 7, "INV-202610-0007")]
    [InlineData("{yy}/{seq}", 3, "26/3")]
    public void Patterns_render(string pattern, int value, string expected) =>
        NumberPattern.Render(pattern, value, new DateOnly(2026, 10, 20)).Should().Be(expected);

    [Theory]
    [InlineData("INV-{yyyy}")]
    [InlineData("{seq}-{dd}")]
    [InlineData("")]
    public void Bad_patterns_are_refused(string pattern) =>
        FluentActions.Invoking(() => NumberPattern.Validate(pattern)).Should().Throw<PortalException>();
}

public class ArrangementPricerTests
{
    private static readonly Guid SiteA = Guid.NewGuid();
    private static readonly Guid SiteB = Guid.NewGuid();
    private static readonly DateOnly From = new(2026, 9, 1);

    private static AttendanceRow Row(Guid site, string shift, decimal regular, decimal overtime = 0, bool approved = true, decimal holiday = 0, int day = 1, Guid? guard = null) =>
        new(Guid.NewGuid(), site, Guid.NewGuid(), guard ?? Guid.NewGuid(), From.AddDays(day - 1), shift, regular, overtime, approved, 0, holiday);

    private static BillingArrangement Arrangement(params ArrangementGroup[] groups) => new() { Name = "Regular", Groups = groups.ToList() };

    private static ArrangementGroup Group(string code, string? shift = null, Guid? site = null, int order = 0, decimal amount = 1_000m, DateOnly? from = null) => new()
    {
        Code = code, Label = code, ShiftName = shift, SiteId = site, SortOrder = order,
        Rates = [new ArrangementRate { Headcount = 1, Basis = RateBasis.DailyPerHead, Amount = amount, EffectiveFrom = from ?? new DateOnly(2026, 1, 1) }],
    };

    private static BillingFormat Format(PricingMethod method = PricingMethod.DailyActual) => new() { Method = method, AgencyFeeRate = 0.2m };

    [Fact]
    public void Rows_go_to_the_first_matching_group_by_shift_and_site()
    {
        var pricing = ArrangementPricer.Build(Arrangement(Group("DS", "day", order: 0), Group("NS", "Night", order: 1), Group("ANY", order: 2)), Format(),
            [Row(SiteA, "Day", 8), Row(SiteB, "NIGHT", 8), Row(SiteA, "Swing", 4)], From, From.AddDays(14));

        pricing.RowsByGroup["DS"].Should().ContainSingle();
        pricing.RowsByGroup["NS"].Should().ContainSingle();
        pricing.RowsByGroup["ANY"].Should().ContainSingle().Which.ShiftName.Should().Be("Swing");
    }

    [Fact]
    public void The_arrangement_scope_keeps_out_other_sites()
    {
        var arrangement = Arrangement(Group("DS"));
        arrangement.SiteId = SiteA;

        var pricing = ArrangementPricer.Build(arrangement, Format(), [Row(SiteA, "Day", 8), Row(SiteB, "Day", 8)], From, From.AddDays(14));

        pricing.RecordCount.Should().Be(1);
    }

    [Fact]
    public void Days_are_regular_hours_over_regular_hours_per_day_and_only_approved_overtime_counts()
    {
        var pricing = ArrangementPricer.Build(Arrangement(Group("DS")), Format(), [Row(SiteA, "Day", 8, 4), Row(SiteA, "Day", 7, 2, approved: false)], From, From.AddDays(14));

        var actual = pricing.Request.Groups.Single().Actual!;
        actual.Days.Should().Be(1.875m);
        actual.RegularHours.Should().Be(15);
        actual.OvertimeHours.Should().Be(4);
        pricing.Request.Groups.Single().PeriodDays.Should().Be(15);
    }

    [Fact]
    public void The_rate_in_force_on_the_first_day_is_used_and_a_missing_rate_blocks()
    {
        var group = Group("DS", amount: 1_000m, from: new DateOnly(2026, 1, 1));
        group.Rates.Add(new ArrangementRate { Headcount = 3, Basis = RateBasis.DailyPerHead, Amount = 1_200m, EffectiveFrom = From, CreatedAt = DateTime.UtcNow });
        group.Rates.Add(new ArrangementRate { Headcount = 3, Basis = RateBasis.DailyPerHead, Amount = 1_500m, EffectiveFrom = From.AddDays(1) });

        var pricing = ArrangementPricer.Build(Arrangement(group), Format(), [], From, From.AddDays(14));
        pricing.Request.Groups.Single().Rate.Amount.Should().Be(1_200m);
        pricing.Request.Groups.Single().Headcount.Should().Be(3);

        var missing = ArrangementPricer.Build(Arrangement(Group("DS", from: From.AddDays(5))), Format(), [], From, From.AddDays(14));
        missing.Blocked.Should().BeTrue();
        missing.Issues.Should().Contain(i => i.Code == "no-rate");
    }

    [Fact]
    public void Holiday_premium_counts_guard_days_worked_on_holidays_only()
    {
        var guard = Guid.NewGuid();
        var rows = new[] { Row(SiteA, "Day", 8, holiday: 8, guard: guard), Row(SiteA, "Day", 4, holiday: 4, guard: guard), Row(SiteA, "Day", 8, day: 2), Row(SiteA, "Day", 8, holiday: 8) };

        var pricing = ArrangementPricer.Build(Arrangement(Group("DS")), Format(PricingMethod.HolidayPremium), rows, From, From.AddDays(14));

        pricing.Request.Groups.Single().Actual!.Days.Should().Be(2, "one guard-day per guard per holiday, however many logs");
        pricing.Request.Groups.Single().HolidayDays.Should().Be(1);
    }

    [Fact]
    public void A_fixed_agency_fee_format_needs_the_fee_on_every_rate()
    {
        var format = new BillingFormat { Method = PricingMethod.Fixed, AgencyFeeMode = AgencyFeeMode.FixedPerHeadMonthly, Inclusive = true };

        ArrangementPricer.Build(Arrangement(Group("K9")), format, [], From, From.AddDays(14)).Issues.Should().Contain(i => i.Code == "no-fixed-fee" && i.Blocking);
    }

    [Fact]
    public void Contract_groups_with_no_time_logs_are_warned_about()
    {
        var pricing = ArrangementPricer.Build(Arrangement(Group("DS")), Format(PricingMethod.ContractDeduction), [], From, From.AddDays(14));

        pricing.Issues.Should().ContainSingle(i => i.Code == "no-attendance" && !i.Blocking).Which.Message.Should().Contain("deducted");
    }
}

public class BillingRunTests
{
    [Fact]
    public async Task Preview_prices_each_arrangement_without_saving()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();
        await f.DailyArrangementAsync();

        var preview = await f.Runs.PreviewAsync(f.Preparer, f.Run());

        preview.CanGenerate.Should().BeTrue();
        var result = preview.Arrangements.Single().Result!;
        // Two 11-hour logs: 22 / 8 = 2.75 days x 1,000; 20% fee; 12% VAT on the fee.
        result.Base.Should().Be(2_750m);
        result.AgencyFee.Should().Be(550m);
        result.Vat.Should().Be(66m);
        result.Gross.Should().Be(3_366m);
        preview.Total.Should().Be(3_366m);
        (await f.Db.Invoices.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Generating_makes_one_draft_per_arrangement_under_one_reference()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();
        await f.DailyArrangementAsync();
        await f.DailyArrangementAsync(name: "Augmentation");

        var run = await f.Runs.GenerateAsync(f.Preparer, f.Run("34"));

        run.ReferenceNo.Should().Be("34");
        run.Invoices.Should().HaveCount(2).And.OnlyContain(i => i.Status == InvoiceStatus.Draft && i.Total == 3_366m);
        var detail = await f.Invoices.GetAsync(f.Preparer, run.Invoices[0].Id);
        detail.ReferenceNo.Should().Be("34");
        detail.Subtotal.Should().Be(3_300m);
        detail.Lines.Sum(l => l.Amount).Should().Be(detail.Subtotal, "the lines add up to the amount before VAT");
        detail.Lines.Should().Contain(l => l.Kind == InvoiceLineKind.AgencyFee && l.Amount == 550m);
        detail.WithholdingExpected.Should().Be(11m);
    }

    [Fact]
    public async Task A_period_already_billed_for_an_arrangement_blocks_a_second_run()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();
        await f.DailyArrangementAsync();
        await f.Runs.GenerateAsync(f.Preparer, f.Run());

        var preview = await f.Runs.PreviewAsync(f.Preparer, f.Run());
        preview.CanGenerate.Should().BeFalse();
        preview.Arrangements.Single().Issues.Should().Contain(i => i.Code == "overlap");

        var again = () => f.Runs.GenerateAsync(f.Preparer, f.Run());
        await again.Should().ThrowAsync<PortalException>().Where(e => e.Status == 409);
    }

    [Fact]
    public async Task Logs_waiting_for_sign_off_block_the_run()
    {
        var f = new FormatFixture();
        await f.SetUpAsync(signedOff: false);
        await f.DailyArrangementAsync();

        var preview = await f.Runs.PreviewAsync(f.Preparer, f.Run());

        preview.CanGenerate.Should().BeFalse();
        preview.Issues.Should().Contain(i => i.Code == "unsigned-logs" && i.Blocking);
    }

    [Fact]
    public async Task Logs_no_arrangement_covers_are_reported()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();
        var format = await f.BuiltInAsync("daily-actual");
        var arrangement = await f.Arrangements.CreateAsync(f.Preparer, f.Client.Id,
            new ArrangementRequest("Night only", format.Id, null, null, null, null, null, 0, true, [new ArrangementGroupRequest(null, "NS", "Night shift", null, null, "Night")]));
        await f.Arrangements.AddRateAsync(f.Preparer, arrangement.Groups[0].Id, new ArrangementRateRequest(1, RateBasis.DailyPerHead, 1_000m, null, null, new DateOnly(2026, 1, 1)));

        var preview = await f.Runs.PreviewAsync(f.Preparer, f.Run());

        preview.UnmatchedRecords.Should().Be(2);
        preview.Issues.Should().Contain(i => i.Code == "unmatched-logs" && !i.Blocking);
        preview.CanGenerate.Should().BeFalse("the only arrangement comes to nothing");
    }

    [Fact]
    public async Task The_reference_is_reused_for_the_same_period_or_taken_from_the_reference_series()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();
        await f.DailyArrangementAsync();

        var none = () => f.Runs.GenerateAsync(f.Preparer, f.Run(reference: null));
        await none.Should().ThrowAsync<PortalException>().WithMessage("*reference*");

        await f.Series.CreateAsync(f.Preparer, new NumberSeriesRequest("Billing cycle", NumberSeriesPurpose.Reference, NumberingMode.Auto, "{seq}", 34, false, true));
        var run = await f.Runs.GenerateAsync(f.Preparer, f.Run(reference: null));
        run.ReferenceNo.Should().Be("34");
        (await f.Series.ListAsync(f.Preparer)).Single().NextValue.Should().Be(35);
    }

    [Fact]
    public async Task Approval_numbers_the_invoice_from_the_arrangement_series()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();
        var series = await f.Series.CreateAsync(f.Preparer, new NumberSeriesRequest("Sales invoice", NumberSeriesPurpose.Invoice, NumberingMode.Auto, "{seq}", 1461, false, true));
        await f.DailyArrangementAsync(series.Id);
        var invoice = (await f.Runs.GenerateAsync(f.Preparer, f.Run())).Invoices.Single();

        await f.Invoices.SubmitAsync(f.Preparer, invoice.Id);
        var approved = await f.Invoices.ApproveAsync(f.Approver, invoice.Id);

        approved.Summary.Number.Should().Be("1461");
        (await f.Series.ListAsync(f.Preparer)).Single().NextPreview.Should().Be("1462");
    }

    [Fact]
    public async Task A_manual_series_needs_the_number_typed_before_approval()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();
        var series = await f.Series.CreateAsync(f.Preparer, new NumberSeriesRequest("SI booklet", NumberSeriesPurpose.Invoice, NumberingMode.Manual, "{seq}", 1, false, true));
        await f.DailyArrangementAsync(series.Id);
        var invoice = (await f.Runs.GenerateAsync(f.Preparer, f.Run())).Invoices.Single();
        (await f.Invoices.GetAsync(f.Preparer, invoice.Id)).ManualNumber.Should().BeTrue();
        await f.Invoices.SubmitAsync(f.Preparer, invoice.Id);

        var act = () => f.Invoices.ApproveAsync(f.Approver, invoice.Id);
        await act.Should().ThrowAsync<PortalException>().WithMessage("*manual*");

        await f.Invoices.SetNumberAsync(f.Preparer, invoice.Id, "1507");
        (await f.Invoices.ApproveAsync(f.Approver, invoice.Id)).Summary.Number.Should().Be("1507");
    }

    [Fact]
    public async Task An_adjustment_is_priced_with_the_format_fee_and_taxes()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();
        await f.DailyArrangementAsync();
        var invoice = (await f.Runs.GenerateAsync(f.Preparer, f.Run())).Invoices.Single();

        var adjusted = await f.Invoices.AddAdjustmentAsync(f.Preparer, invoice.Id, new AdjustmentRequest("Less: post vacant Oct 1", -100m, "Client report"));

        // 2,650 personnel + 20% fee 530 = 3,180; VAT 63.60 on the fee.
        adjusted.Subtotal.Should().Be(3_180m);
        adjusted.VatAmount.Should().Be(63.60m);
        adjusted.Summary.Total.Should().Be(3_243.60m);
        adjusted.Lines.Sum(l => l.Amount).Should().Be(adjusted.Subtotal);
        adjusted.Lines.Last().Kind.Should().Be(InvoiceLineKind.Adjustment);

        var removed = await f.Invoices.RemoveAdjustmentAsync(f.Preparer, invoice.Id, adjusted.Lines.Last().Id);
        removed.Summary.Total.Should().Be(3_366m);
    }

    [Fact]
    public async Task The_computation_keeps_the_format_as_it_was_when_priced()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();
        var custom = await f.CustomAsync("daily-actual", "Metro day");
        var arrangement = await f.DailyArrangementAsync(formatId: custom.Id);
        var invoice = (await f.Runs.GenerateAsync(f.Preparer, f.Run())).Invoices.Single();
        var format = await f.Formats.GetAsync(f.Preparer, arrangement.BillingFormatId);
        await f.Formats.UpdateAsync(f.Preparer, format.Id, BillingFormatServiceTests.Request(format) with { AgencyFeeRate = 0.5m, Title = "CHANGED" });

        var computation = await f.Invoices.ComputationAsync(f.Preparer, invoice.Id);

        computation.Format.Version.Should().Be(1);
        computation.Format.Title.Should().Be("STATEMENT OF ACCOUNT");
        computation.Format.Fees.AgencyFeeRate.Should().Be(0.20m);
        computation.Format.Groups.Single().Amount.Should().Be(1_000m);
        computation.Result.Gross.Should().Be(3_366m);
    }
}

public class InvoiceAttachmentTests
{
    [Fact]
    public async Task Attachments_follow_the_invoice_and_client_visibility()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();
        await f.DailyArrangementAsync();
        var invoice = (await f.Runs.GenerateAsync(f.Preparer, f.Run())).Invoices.Single();
        var upload = new UploadedFile("ot-request.pdf", "application/pdf", BillingFixture.Pdf);

        var shown = await f.Attachments.UploadAsync(f.Preparer, invoice.Id, new AttachmentRequest(AttachmentCategory.OvertimeRequest, "", 1, true, true), upload);
        var hidden = await f.Attachments.UploadAsync(f.Preparer, invoice.Id, new AttachmentRequest(AttachmentCategory.SignedDtr, "Internal DTR", 2, true, false), upload);
        shown.Title.Should().Be("ot-request");

        (await f.Attachments.ListAsync(f.Preparer, invoice.Id)).Should().HaveCount(2);
        (await f.Invoices.GetAsync(f.Preparer, invoice.Id)).Attachments.Should().Be(2);

        await f.Invoices.SubmitAsync(f.Preparer, invoice.Id);
        await f.Invoices.ApproveAsync(f.Approver, invoice.Id);
        await f.Invoices.IssueAsync(f.Approver, invoice.Id);

        var client = f.ClientUser(Permissions.InvoicesView, Permissions.InvoicesDownload);
        (await f.Attachments.ListAsync(client, invoice.Id)).Should().ContainSingle().Which.Id.Should().Be(shown.Id);
        var open = () => f.Attachments.OpenAsync(client, hidden.Id);
        await open.Should().ThrowAsync<PortalException>().Where(e => e.Status == 404);
        var (content, name, _) = await f.Attachments.OpenAsync(client, shown.Id);
        name.Should().Be("ot-request.pdf");
        content.Length.Should().Be(BillingFixture.Pdf.Length);

        var remove = () => f.Attachments.RemoveAsync(f.Preparer, shown.Id);
        await remove.Should().ThrowAsync<PortalException>().WithMessage("*already issued*");
    }

    [Fact]
    public async Task Only_pdf_and_images_are_accepted()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();
        await f.DailyArrangementAsync();
        var invoice = (await f.Runs.GenerateAsync(f.Preparer, f.Run())).Invoices.Single();

        var act = () => f.Attachments.UploadAsync(f.Preparer, invoice.Id, new AttachmentRequest(AttachmentCategory.Annex, "x", 0, true, true),
            new UploadedFile("x.exe", "application/pdf", "MZ\0\0"u8.ToArray()));

        await act.Should().ThrowAsync<PortalException>();
    }
}
