using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Core.Services.Billing.Documents;
using ClientPortal.Core.Services.Billing.Formats;
using ClientPortal.Core.Services.Billing.Pricing;
using ClientPortal.Domain.Entities;
using ClientPortal.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using PdfSharp.Pdf.IO;

namespace ClientPortal.Tests;

/// <summary>The Waterfront regular billing laid out with the contract-deduction preset.</summary>
public class BillingDocumentBuilderTests
{
    private static readonly DateOnly From = new(2026, 9, 1);
    private static readonly DateOnly To = new(2026, 9, 15);

    private static (BillingDocument Document, PricedResult Result) Waterfront(
        bool forClient = false, IReadOnlyList<AnnexRef>? annexes = null, Func<SectionConfig, SectionConfig>? tweak = null,
        IReadOnlyList<AttendanceSnapshotRow>? extraRows = null, IReadOnlyList<SectionConfig>? extraSections = null)
    {
        var preset = FormatPresets.Find("contract-deduction")!;
        var p = new PricingParams(PricingMethod.ContractDeduction);
        var fees = new FeeRules(AgencyFeeMode.PercentOfBase, 0.17m);
        var request = new PricingRequest(p, fees,
        [
            new("DS", "Day Shift - 12 hrs", 22, new RateInput(RateBasis.MonthlyPerHead, 33_271.625m), 15, new WorkTotals(RegularHours: 2640 - 14_089 / 60m, OvertimeHours: 1320 - 7_082 / 60m)),
            new("NS", "Night Shift - 12 hrs", 17, new RateInput(RateBasis.MonthlyPerHead, 35_049.125m), 15, new WorkTotals(RegularHours: 2040 - 3_473 / 60m, OvertimeHours: 1020 - 1_911 / 60m)),
        ]);
        var result = BillingEngine.Default.Price(request);
        var sections = preset.Sections.Select(s => tweak?.Invoke(s) ?? s).Concat(extraSections ?? []).ToList();
        var signatories = FormatDocument.ApplyOverrides(preset.Signatories,
            [new SignatoryOverride("Checked & approved by", "Mr. Carmelo A. Inocando", "Security Manager", "Waterfront Cebu City Hotel & Casino")]);
        var format = new InvoiceFormatSnapshot(Guid.NewGuid(), preset.Name, 1, "REGULAR POSTING BILLING SUMMARY", Guid.NewGuid(), "Regular posting", null, p, fees, sections,
            signatories, new Dictionary<string, string>(),
            [new GroupSnapshot("DS", "Day Shift - 12 hrs", 22, RateBasis.MonthlyPerHead, 33_271.625m, null, 39_606.54m),
             new GroupSnapshot("NS", "Night Shift - 12 hrs", 17, RateBasis.MonthlyPerHead, 35_049.125m, null, 41_722.48m)]);

        var rows = new List<AttendanceSnapshotRow>
        {
            Row("DS", "G1", "Arnofo, Elizabeth", From, "Day", 8, 4, late: 30),
            Row("DS", "G1", "Arnofo, Elizabeth", From.AddDays(1), "Day", 8, 4),
            Row("NS", "G2", "Barulo, Romnick", From, "Night", 8, 4),
            Row("NS", "G1", "Arnofo, Elizabeth", From.AddDays(2), "Night", 8, 4),
        };
        rows.AddRange(extraRows ?? []);
        var header = new DocumentHeader("JDA Security Services Inc.", format.Title, "WATERFRONT CEBU CITY HOTEL AND CASINO", "Salinas Drive, Lahug, Cebu City", null, null,
            "34", "1461", new DateOnly(2026, 9, 21), From, To, "Issued");
        return (BillingDocumentBuilder.Build(format, result, rows, header, "Lucena Jane Alcala", "Ms. Marivic Soco", annexes ?? [], forClient), result);
    }

    private static AttendanceSnapshotRow Row(string group, string code, string name, DateOnly date, string shift, decimal regular, decimal overtime, int late = 0) =>
        new(group, date, "Waterfront", "Main", code, name, shift, date.ToDateTime(new TimeOnly(shift == "Night" ? 19 : 7, 0)),
            date.ToDateTime(new TimeOnly(shift == "Night" ? 7 : 19, 0)).AddDays(shift == "Night" ? 1 : 0), regular, overtime, 0, 0, late, 0,
            [new SnapshotPunch(date.ToDateTime(new TimeOnly(7, 0)), "in")]);

    [Fact]
    public void The_sections_follow_the_format_order()
    {
        var (document, _) = Waterfront();

        document.Sections.Select(s => s.Type).Should().Equal(SectionTypes.CoverSummary, SectionTypes.StatementOfAccount, SectionTypes.PayrollSummaryHours, SectionTypes.DtrGrid);
        document.Sections[0].Title.Should().Be("REGULAR POSTING BILLING SUMMARY");
        document.Sections[1].Pages.Select(p => p.Heading).Should().Equal("Day Shift - 12 hrs", "Night Shift - 12 hrs");
    }

    [Fact]
    public void The_billing_summary_matches_the_printed_one()
    {
        var (document, _) = Waterfront();
        var page = document.Sections[0].Pages.Single();

        var table = page.Blocks.OfType<TableBlock>().Single();
        table.Rows.Select(r => r[^1].Number).Should().Equal(395_718.57m, 343_258.14m);
        table.Rows[0].Select(c => c.Text).Should().Equal("Day Shift - 12 hrs", "1461", "22", "39,606.54", "395,718.57");
        table.Footer.Single()[^1].Text.Should().Be("738,976.71");

        var summary = page.Blocks.OfType<AmountsBlock>().First();
        summary.Lines.Select(l => l.Amount).Should().Equal(622_558.31m, 56_674.10m, 49_160.81m, 12_700.19m, 741_093.41m, -2_116.70m, 738_976.71m);

        var cost = page.Blocks.OfType<AmountsBlock>().Single(b => b.Caption == "Cost summary");
        cost.Lines.Single(l => l.Label.Contains("Day Shift")).Quantity.Should().Be(29.40m);
        cost.Lines.Single(l => l.Label.Contains("Day Shift")).Amount.Should().BeApproximately(-38_819.91m, 0.02m);
        cost.Lines.Single(l => l.Label.Contains("Night Shift")).Quantity.Should().Be(7.48m);

        var vat = page.Blocks.OfType<FieldsBlock>().Single(f => f.Fields.Any(x => x.Label == "VATable sales"));
        vat.Fields.Select(f => f.Value).Should().Equal("105,834.91", "622,558.31", "0.00", "12,700.19", "(2,116.70)");
    }

    [Fact]
    public void Signatures_take_the_preparer_approver_and_the_client_override()
    {
        var (document, _) = Waterfront();

        var signatures = document.Sections[0].Pages.Single().Blocks.OfType<SignaturesBlock>().Single().Signatures;
        signatures.Should().ContainEquivalentOf(new Signature("Prepared by", "Lucena Jane Alcala", null, "JDA Security Services Inc."));
        signatures.Should().ContainEquivalentOf(new Signature("Approved by", "Ms. Marivic Soco", null, "JDA Security Services Inc."));
        signatures.Should().ContainEquivalentOf(new Signature("Checked & approved by", "Mr. Carmelo A. Inocando", "Security Manager", "Waterfront Cebu City Hotel & Casino"));
        document.Sections.Single(s => s.Type == SectionTypes.PayrollSummaryHours).Pages.Single().Blocks.OfType<SignaturesBlock>().Should().BeEmpty();
    }

    [Fact]
    public void The_statement_of_account_lists_each_line_with_its_computation_and_people()
    {
        var (document, _) = Waterfront();
        var day = document.Sections[1].Pages[0];

        var computation = day.Blocks.OfType<AmountsBlock>().Single();
        computation.Lines.Select(l => l.Amount).Should().Equal(365_987.88m, -21_702.03m, -10_908.78m, 333_377.06m, 56_674.10m, 6_800.89m, -1_133.48m, 395_718.57m);
        var people = day.Blocks.OfType<TableBlock>().Single();
        people.Rows.Should().HaveCount(1 + 5, "one guard plus five empty rows");
        people.Rows[0].Select(c => c.Text).Take(4).Should().Equal("Arnofo, Elizabeth", "2.00", "16.00", "8.00");
        day.Blocks.OfType<FieldsBlock>().Single().Fields.Should().Contain(new Field("Total no. hrs required", "2,640.00"));
    }

    [Fact]
    public void The_dtr_grid_splits_day_and_night_and_counts_manning()
    {
        var (document, _) = Waterfront();
        var grid = document.Sections.Single(s => s.Type == SectionTypes.DtrGrid).Pages.Single().Blocks.OfType<TableBlock>().Single();

        grid.Columns.Should().HaveCount(2 + 15 * 2 + 8);
        var arnofo = grid.Rows.Single(r => r[1].Text == "Arnofo, Elizabeth");
        arnofo[2].Text.Should().Be("12", "Sept 1, day shift");
        arnofo[3].Text.Should().BeEmpty("no night shift on Sept 1");
        arnofo[7].Text.Should().Be("12", "Sept 3, night shift");
        var manning = grid.Footer[1];
        manning[2].Number.Should().Be(1);
        manning[3].Number.Should().Be(1);
        grid.Rows.Single(r => r[1].Text == "Arnofo, Elizabeth")[2 + 30 + 4].Number.Should().Be(0.5m, "30 minutes late on a day shift");
    }

    [Fact]
    public void The_payroll_summary_totals_hours_and_days()
    {
        var (document, _) = Waterfront();
        var table = document.Sections.Single(s => s.Type == SectionTypes.PayrollSummaryHours).Pages.Single().Blocks.OfType<TableBlock>().Single();

        table.Footer.Should().HaveCount(2);
        table.Footer[0][3].Number.Should().Be(32m);
        table.Footer[1][3].Number.Should().Be(4m);
        table.Rows.Single(r => r[0].Text == "Barulo, Romnick")[1].Number.Should().Be(35_049.125m / 30);
    }

    private static AttendanceSnapshotRow DayOff(string code, string name, DateOnly date, bool absent = false, string? leave = null, string dayType = DtrDayTypes.Regular) =>
        new("DS", date, "Waterfront", "Main", code, name, "Day", null, null, 0, 0, 0, 0, 0, 0, [], DayType: dayType, Absent: absent,
            LeaveHours: leave is null ? 0 : 8, LeaveType: leave, LeavePaid: leave is not null);

    [Fact]
    public void Days_off_print_their_code_on_the_calendar_and_are_not_counted_as_shifts_or_manning()
    {
        var (document, _) = Waterfront(
            extraRows:
            [
                DayOff("G2", "Barulo, Romnick", From.AddDays(1), absent: true),
                DayOff("G2", "Barulo, Romnick", From.AddDays(2), leave: "Vacation Leave"),
                DayOff("G2", "Barulo, Romnick", From.AddDays(3), dayType: DtrDayTypes.RestDay),
            ],
            extraSections: [new SectionConfig(SectionTypes.DetachmentCalendar)]);

        var calendar = document.Sections.Single(s => s.Type == SectionTypes.DetachmentCalendar).Pages.Single().Blocks.OfType<TableBlock>().Single();
        var barulo = calendar.Rows.Single(r => r[1].Text == "Barulo, Romnick");
        barulo.Skip(3).Take(4).Select(c => c.Text).Should().Equal("AB", "VL", "DO", "");
        barulo.Skip(3).Take(3).Should().OnlyContain(c => c.Shade);
        barulo[2 + 15 + 1].Number.Should().Be(1, "only the night he worked counts");

        var grid = document.Sections.Single(s => s.Type == SectionTypes.DtrGrid).Pages.Single().Blocks.OfType<TableBlock>().Single();
        grid.Footer[1][2 + 2].Number.Should().Be(1, "on Sept 2 only Arnofo worked; Barulo was absent");

        var payroll = document.Sections.Single(s => s.Type == SectionTypes.PayrollSummaryHours).Pages.Single().Blocks.OfType<TableBlock>().Single();
        payroll.Rows.Single(r => r[0].Text == "Barulo, Romnick")[2].Number.Should().Be(8, "paid vacation leave");
    }

    [Fact]
    public void Holiday_hours_and_their_overtime_go_to_the_legal_or_special_columns_without_double_counting()
    {
        var legal = Row("DS", "G3", "Cruz, Ana", From.AddDays(4), "Day", 0, 4) with
        {
            Holiday = 8, LegalHoliday = 8, HolidayOvertime = 4, DayType = DtrDayTypes.Legal,
        };
        var special = Row("DS", "G3", "Cruz, Ana", From.AddDays(5), "Day", 0, 2) with
        {
            Holiday = 8, SpecialHoliday = 8, HolidayOvertime = 2, DayType = DtrDayTypes.Special,
        };
        var (document, _) = Waterfront(extraRows: [legal, special]);

        var payroll = document.Sections.Single(s => s.Type == SectionTypes.PayrollSummaryHours).Pages.Single().Blocks.OfType<TableBlock>().Single();
        var keys = payroll.Columns.Select(c => c.Key).ToList();
        var cruz = payroll.Rows.Single(r => r[0].Text == "Cruz, Ana");
        cruz[keys.IndexOf("overtime")].Number.Should().Be(0, "all of her overtime was on holidays");
        cruz[keys.IndexOf("specialHoliday")].Number.Should().Be(8);
        cruz[keys.IndexOf("legalHoliday")].Number.Should().Be(12, "legal holiday hours with their overtime");
    }

    [Fact]
    public void Logs_frozen_before_the_holiday_split_still_print_holiday_hours_as_special()
    {
        var old = Row("DS", "G3", "Cruz, Ana", From.AddDays(4), "Day", 0, 0) with { Holiday = 8 };
        var (document, _) = Waterfront(extraRows: [old]);

        var payroll = document.Sections.Single(s => s.Type == SectionTypes.PayrollSummaryHours).Pages.Single().Blocks.OfType<TableBlock>().Single();
        var keys = payroll.Columns.Select(c => c.Key).ToList();
        var cruz = payroll.Rows.Single(r => r[0].Text == "Cruz, Ana");
        (cruz[keys.IndexOf("specialHoliday")].Number, cruz[keys.IndexOf("legalHoliday")].Number).Should().Be((8m, 0m));
    }

    [Fact]
    public void Clients_do_not_see_sections_marked_internal()
    {
        var (document, _) = Waterfront(forClient: true, tweak: s => s.Type == SectionTypes.DtrGrid ? s with { ClientVisible = false } : s);

        document.Sections.Select(s => s.Type).Should().NotContain(SectionTypes.DtrGrid);
    }

    [Fact]
    public void Wording_follows_the_terminology()
    {
        var preset = FormatPresets.Find("contract-deduction")!;
        var (document, result) = Waterfront();
        var ctx = new SectionContext(
            new InvoiceFormatSnapshot(Guid.NewGuid(), "x", 1, "T", Guid.NewGuid(), "x", null, new PricingParams(PricingMethod.ContractDeduction), new FeeRules(), preset.Sections,
                [], new Dictionary<string, string> { ["guards"] = "personnel" }, []),
            result, [], document.Header, null, null, []);

        ctx.Term("guards").Should().Be("personnel");
        ctx.Term("Guards").Should().Be("Personnel");
        ctx.Term("post").Should().Be("post");
    }

    [Fact]
    public void The_pdf_has_a_page_per_section_page_plus_the_attachments()
    {
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");
        var annexes = new List<AnnexRef> { new(Guid.NewGuid(), "OT request", "ot.png", "image/png"), new(Guid.NewGuid(), "Signed DTR", "dtr.pdf", "application/pdf") };
        var (document, _) = Waterfront(annexes: annexes);
        var renderer = new QuestPdfPacketRenderer();
        var scanned = renderer.Render(new BillingDocument(document.Header, [document.Sections[0]], []), [], null);

        var pdf = renderer.Render(document, [new AnnexFile(annexes[0], png), new AnnexFile(annexes[1], scanned), new AnnexFile(annexes[1], "not a pdf"u8.ToArray())], png);

        System.Text.Encoding.ASCII.GetString(pdf, 0, 5).Should().Be("%PDF-");
        using var read = PdfReader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import);
        var generatedPages = document.Sections.Sum(s => s.Pages.Count);
        read.PageCount.Should().BeGreaterThanOrEqualTo(generatedPages + 1 + 1, "every section page, the image, and the appended PDF (the broken one is skipped)");
    }
}

public class BillingDocumentServiceTests
{
    [Fact]
    public async Task A_run_freezes_each_invoice_s_own_logs_and_the_packet_is_built_from_them()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();
        await f.DailyArrangementAsync();
        var invoice = (await f.Runs.GenerateAsync(f.Preparer, f.Run())).Invoices.Single();
        var service = new BillingDocumentService(f.Db, f.Files, new QuestPdfPacketRenderer());

        var snapshot = await f.Db.InvoiceSnapshots.SingleAsync(s => s.InvoiceId == invoice.Id);
        snapshot.RecordCount.Should().Be(2);
        snapshot.Content.Should().Contain("\"groupKey\":\"DS\"").And.Contain("Juan Dela Cruz");

        var document = await service.DocumentAsync(f.Preparer, invoice.Id);
        document.Header.ReferenceNo.Should().Be("34");
        document.Header.Status.Should().Be("Draft");
        document.Sections.Should().Contain(s => s.Type == SectionTypes.AttendanceSummary);

        var (content, name) = await service.PacketPdfAsync(f.Preparer, invoice.Id);
        System.Text.Encoding.ASCII.GetString(content, 0, 5).Should().Be("%PDF-");
        name.Should().Be("billing-34-draft.pdf");
    }

    [Fact]
    public async Task Approval_does_not_replace_the_frozen_logs()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();
        await f.DailyArrangementAsync();
        var invoice = (await f.Runs.GenerateAsync(f.Preparer, f.Run())).Invoices.Single();
        var before = (await f.Db.InvoiceSnapshots.SingleAsync(s => s.InvoiceId == invoice.Id)).Content;

        await f.Invoices.SubmitAsync(f.Preparer, invoice.Id);
        await f.Invoices.ApproveAsync(f.Approver, invoice.Id);

        (await f.Db.InvoiceSnapshots.SingleAsync(s => s.InvoiceId == invoice.Id)).Content.Should().Be(before);
    }

    [Fact]
    public async Task Clients_get_the_packet_only_once_it_is_approved_and_without_hidden_attachments()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();
        await f.DailyArrangementAsync();
        var invoice = (await f.Runs.GenerateAsync(f.Preparer, f.Run())).Invoices.Single();
        var pdf = new UploadedFile("dtr.pdf", "application/pdf", BillingFixture.Pdf);
        await f.Attachments.UploadAsync(f.Preparer, invoice.Id, new AttachmentRequest(AttachmentCategory.SignedDtr, "Signed DTR", 0, true, true), pdf);
        await f.Attachments.UploadAsync(f.Preparer, invoice.Id, new AttachmentRequest(AttachmentCategory.Other, "Internal", 1, true, false), pdf);
        var service = new BillingDocumentService(f.Db, f.Files, new QuestPdfPacketRenderer());
        var client = f.ClientUser(Permissions.InvoicesView, Permissions.InvoicesDownload);

        var early = () => service.DocumentAsync(client, invoice.Id);
        await early.Should().ThrowAsync<PortalException>().Where(e => e.Status == 404);

        await f.Invoices.SubmitAsync(f.Preparer, invoice.Id);
        await f.Invoices.ApproveAsync(f.Approver, invoice.Id);
        (await service.DocumentAsync(f.Preparer, invoice.Id)).Annexes.Should().HaveCount(2);
        var forClient = await service.DocumentAsync(client, invoice.Id);
        forClient.Annexes.Should().ContainSingle().Which.Title.Should().Be("Signed DTR");
        forClient.Header.Status.Should().Be("Approved");
    }

    [Fact]
    public async Task An_hours_priced_invoice_has_no_packet()
    {
        var f = new FormatFixture();
        await f.SetUpAsync();
        var legacy = await f.Invoices.GenerateAsync(f.Preparer, f.Request());
        var service = new BillingDocumentService(f.Db, f.Files, new QuestPdfPacketRenderer());

        var act = () => service.DocumentAsync(f.Preparer, legacy.Summary.Id);

        await act.Should().ThrowAsync<PortalException>().Where(e => e.Status == 404);
    }
}
