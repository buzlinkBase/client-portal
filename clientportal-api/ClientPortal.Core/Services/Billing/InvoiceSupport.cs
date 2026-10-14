using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClientPortal.Core.Services.Billing;

/// <summary>Today's date where the clients are (Philippine time), so a due date does not tick over at 8 a.m.</summary>
public static class LocalClock
{
    private static readonly TimeSpan Offset = TimeSpan.FromHours(8);

    public static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime + Offset);
}

public static class InvoiceMapper
{
    public static InvoiceSummaryDto ToSummary(Invoice i, string clientName, DateOnly today)
    {
        var balance = Balance(i);
        var overdue = i.Status == InvoiceStatus.Issued && balance > 0 && i.DueDate < today;
        return new InvoiceSummaryDto(
            i.Id, i.ClientId, clientName, i.Number, i.Source, i.Status, i.PaymentStatus, DisplayStatus(i, overdue), i.Delivery, i.ShowInPortal,
            i.PeriodFrom, i.PeriodTo, i.InvoiceDate, i.DueDate, i.Total, i.MemoTotal, i.AmountPaid, balance, overdue ? today.DayNumber - i.DueDate.DayNumber : 0, i.FileKey is not null);
    }

    /// <summary>What the client still owes on an invoice: its total, plus debit memos, minus credit memos, minus what has been paid.</summary>
    public static decimal Balance(Invoice i) => i.Total + i.MemoTotal - i.AmountPaid;

    /// <summary>Nothing owed means paid (a credit memo can settle an invoice that was never paid); something paid but still owing is partial.</summary>
    public static PaymentStatus PaymentStatusFor(Invoice i) =>
        Balance(i) <= 0 ? PaymentStatus.Paid : i.AmountPaid > 0 ? PaymentStatus.PartiallyPaid : PaymentStatus.Unpaid;

    /// <summary>What a person reads: the workflow step until the invoice is issued, then how much of it has been paid.</summary>
    public static string DisplayStatus(Invoice i, bool overdue) => i.Status switch
    {
        InvoiceStatus.Voided => "Voided",
        InvoiceStatus.Issued when i.PaymentStatus == PaymentStatus.Paid => "Paid",
        InvoiceStatus.Issued when overdue => "Overdue",
        InvoiceStatus.Issued when i.PaymentStatus == PaymentStatus.PartiallyPaid => "PartiallyPaid",
        _ => i.Status.ToString(),
    };

    public static PaymentSummaryDto ToSummary(Payment p, decimal allocated) => new(
        p.Id, p.PaymentDate, p.Amount, p.Method, p.Reference, p.Status, p.SubmittedByClient, p.CheckStatus, p.ReceiptNumber, p.RejectReason, p.ProofKey is not null,
        allocated, Math.Max(0, p.Amount - allocated), p.ClaimedInvoiceId);
}

/// <summary>The time-log line saved with an invoice.</summary>
public sealed record SnapshotRow(
    DateOnly Date, string Site, string Guard, string Shift, DateTime? TimeIn, DateTime? TimeOut, decimal Regular, decimal Overtime, decimal NightDiff, decimal Holiday);

public static class SnapshotCsv
{
    public static string Render(IReadOnlyList<SnapshotRow> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Date,Site,Guard,Shift,Time in,Time out,Regular,Overtime,Night diff,Holiday");
        foreach (var r in rows)
        {
            sb.AppendLine(string.Join(',',
                r.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Cell(r.Site), Cell(r.Guard), Cell(r.Shift),
                r.TimeIn?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "", r.TimeOut?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "",
                r.Regular.ToString(CultureInfo.InvariantCulture), r.Overtime.ToString(CultureInfo.InvariantCulture),
                r.NightDiff.ToString(CultureInfo.InvariantCulture), r.Holiday.ToString(CultureInfo.InvariantCulture)));
        }
        return sb.ToString();
    }

    private static string Cell(string value)
    {
        // A cell starting with = + - @ is run as a formula by Excel; a leading apostrophe keeps names inert.
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@')
            value = "'" + value;
        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }
}

/// <summary>A printable invoice page (the browser's "Save as PDF" makes the PDF). Everything user-supplied is HTML-encoded.</summary>
public static class InvoiceHtml
{
    public static string Render(Invoice invoice, ClientBillingProfile? profile, string clientName, string agencyName)
    {
        static string E(string? v) => WebUtility.HtmlEncode(v ?? string.Empty);
        static string M(decimal v) => v.ToString("N2", CultureInfo.InvariantCulture);

        var sb = new StringBuilder();
        sb.Append("<!doctype html><html><head><meta charset=\"utf-8\"><title>").Append(E(invoice.Number ?? "Invoice")).Append("</title><style>")
            .Append("body{font-family:Arial,sans-serif;color:#222;margin:32px}h1{font-size:22px;margin:0}table{border-collapse:collapse;width:100%;margin-top:16px}")
            .Append("th,td{border-bottom:1px solid #ddd;padding:6px 8px;text-align:left;font-size:13px}th.r,td.r{text-align:right}.muted{color:#666;font-size:12px}")
            .Append(".tot td{border:0;font-weight:bold}@media print{.noprint{display:none}}</style></head><body>");
        sb.Append("<div class=\"noprint muted\">Use your browser's Print and choose Save as PDF.</div>");
        sb.Append("<h1>").Append(E(agencyName)).Append("</h1><p class=\"muted\">Billing statement</p>");
        sb.Append("<p><b>").Append(E(invoice.Number ?? "DRAFT")).Append("</b> &nbsp; ").Append(invoice.Status == InvoiceStatus.Voided ? "<b>(VOIDED)</b>" : string.Empty).Append("<br>");
        sb.Append("Bill to: ").Append(E(profile?.LegalName is { Length: > 0 } ? profile.LegalName : clientName)).Append("<br>");
        if (!string.IsNullOrWhiteSpace(profile?.Address)) sb.Append(E(profile!.Address)).Append("<br>");
        if (!string.IsNullOrWhiteSpace(profile?.Tin)) sb.Append("TIN: ").Append(E(profile!.Tin)).Append("<br>");
        sb.Append("Period: ").Append(invoice.PeriodFrom.ToString("yyyy-MM-dd")).Append(" to ").Append(invoice.PeriodTo.ToString("yyyy-MM-dd")).Append("<br>");
        sb.Append("Invoice date: ").Append(invoice.InvoiceDate.ToString("yyyy-MM-dd")).Append(" &nbsp; Due: ").Append(invoice.DueDate.ToString("yyyy-MM-dd")).Append("</p>");

        sb.Append("<table><tr><th>Description</th><th class=\"r\">Quantity</th><th class=\"r\">Rate</th><th class=\"r\">Amount</th></tr>");
        foreach (var line in invoice.Lines.OrderBy(l => l.SortOrder))
        {
            sb.Append("<tr><td>").Append(E(line.Description));
            if (!string.IsNullOrWhiteSpace(line.Reason)) sb.Append("<br><span class=\"muted\">").Append(E(line.Reason)).Append("</span>");
            sb.Append("</td><td class=\"r\">").Append(M(line.Quantity)).Append("</td><td class=\"r\">").Append(M(line.UnitRate)).Append("</td><td class=\"r\">")
                .Append(M(line.Amount)).Append("</td></tr>");
        }
        sb.Append("</table><table class=\"tot\">");
        sb.Append("<tr><td class=\"r\">Subtotal</td><td class=\"r\" width=\"140\">").Append(M(invoice.Subtotal)).Append("</td></tr>");
        sb.Append("<tr><td class=\"r\">VAT</td><td class=\"r\">").Append(M(invoice.VatAmount)).Append("</td></tr>");
        sb.Append("<tr><td class=\"r\">Total due</td><td class=\"r\">PHP ").Append(M(invoice.Total)).Append("</td></tr></table>");
        if (!string.IsNullOrWhiteSpace(profile?.PaymentInstructions))
            sb.Append("<p class=\"muted\"><b>Payment instructions</b><br>").Append(E(profile!.PaymentInstructions).Replace("\n", "<br>")).Append("</p>");
        sb.Append("<p class=\"muted\">This is a billing statement, not an official BIR invoice or receipt.</p></body></html>");
        return sb.ToString();
    }
}

public interface IInvoiceMailer
{
    /// <summary>Emails the invoice to the billing contacts and records the attempt. A failure is recorded, not thrown.</summary>
    Task<InvoiceDelivery> SendAsync(Invoice invoice, ClientBillingProfile? profile, string clientName, IReadOnlyList<string> extraEmails, string sentBy, CancellationToken ct = default);
}

public sealed class InvoiceMailer(IPortalDb db, IEmailSender email, IOptions<PortalSettings> options, TimeProvider clock) : IInvoiceMailer
{
    public async Task<InvoiceDelivery> SendAsync(Invoice invoice, ClientBillingProfile? profile, string clientName, IReadOnlyList<string> extraEmails, string sentBy, CancellationToken ct = default)
    {
        var recipients = BillingProfileService.SplitEmails(profile?.BillingEmails).Concat(extraEmails).Distinct().ToList();
        var now = clock.GetUtcNow().UtcDateTime;
        var delivery = new InvoiceDelivery
        {
            AgencyId = invoice.AgencyId, InvoiceId = invoice.Id, ToEmails = string.Join(", ", recipients), At = now, SentBy = sentBy, CreatedAt = now, UpdatedAt = now,
        };

        if (recipients.Count == 0)
        {
            delivery.Error = "There is no billing email on file for this client.";
        }
        else
        {
            var link = $"{options.Value.PortalBaseUrl.TrimEnd('/')}/invoices/{invoice.Id}";
            var body = $"<p>Hello,</p><p>Billing statement <b>{WebUtility.HtmlEncode(invoice.Number)}</b> for {WebUtility.HtmlEncode(clientName)} is ready.</p>"
                       + $"<p>Amount due: <b>PHP {invoice.Total:N2}</b><br>Due date: <b>{invoice.DueDate:yyyy-MM-dd}</b></p>"
                       + (string.IsNullOrWhiteSpace(profile?.PaymentInstructions) ? string.Empty : $"<p>{WebUtility.HtmlEncode(profile!.PaymentInstructions).Replace("\n", "<br>")}</p>")
                       + $"<p><a href=\"{link}\">View and download your invoice</a> (sign-in required).</p>";
            try
            {
                foreach (var to in recipients)
                    await email.SendAsync(to, $"Billing statement {invoice.Number}", body, ct);
                delivery.Succeeded = true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                delivery.Error = ex.Message.Length > 450 ? ex.Message[..450] : ex.Message;
            }
        }

        db.InvoiceDeliveries.Add(delivery);
        return delivery;
    }
}

public static class SnapshotJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Write(IReadOnlyList<SnapshotRow> rows) => JsonSerializer.Serialize(rows, Options);

    public static IReadOnlyList<SnapshotRow> Read(string json) => JsonSerializer.Deserialize<List<SnapshotRow>>(json, Options) ?? [];
}

public static class InvoiceNumbering
{
    /// <summary>
    /// Takes the next number of the year's series. The sequence row is changed in the same save as the invoice that receives the
    /// number, and its concurrency token makes a second writer fail and retry, so a number is never used twice and never skipped.
    /// </summary>
    public static async Task<string> NextAsync(IPortalDb db, Guid agencyId, string prefix, int year, DateTime now, CancellationToken ct)
    {
        var sequence = await db.InvoiceSequences.FirstOrDefaultAsync(s => s.AgencyId == agencyId && s.Prefix == prefix && s.Year == year, ct);
        if (sequence is null)
        {
            sequence = new InvoiceSequence { AgencyId = agencyId, Prefix = prefix, Year = year, NextValue = 1, CreatedAt = now };
            db.InvoiceSequences.Add(sequence);
        }

        var value = sequence.NextValue;
        sequence.NextValue = value + 1;
        sequence.Version = Guid.NewGuid();
        sequence.UpdatedAt = now;
        return $"{prefix}-{year}-{value:D6}";
    }
}
