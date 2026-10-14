using System.Globalization;
using System.Net;
using System.Text;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services.Billing;

public interface IStatementService
{
    Task<StatementDto> BuildAsync(Actor actor, Guid? clientId, DateOnly from, DateOnly to, CancellationToken ct = default);
    Task<string> RenderHtmlAsync(Actor actor, Guid? clientId, DateOnly from, DateOnly to, CancellationToken ct = default);
    Task<int> EmailAsync(Actor actor, Guid clientId, DateOnly from, DateOnly to, CancellationToken ct = default);
}

/// <summary>
/// A client's statement of account: everything billed, adjusted and paid over a period, with a running balance. Billed amounts are issued
/// invoices and debit memos, credited amounts are credit memos and confirmed payments (a post-dated or bounced check is not counted).
/// A client user sees only the invoices that were made visible to the portal.
/// </summary>
public sealed class StatementService(IPortalDb db, IEmailSender email, TimeProvider clock) : IStatementService
{
    public async Task<StatementDto> BuildAsync(Actor actor, Guid? clientId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (to < from)
            throw new PortalException("The end date is before the start date.");
        var (client, portalOnly) = await ResolveAsync(actor, clientId, ct);

        var invoiceQuery = db.Invoices.Where(i => i.ClientId == client.Id && i.Status == InvoiceStatus.Issued && i.InvoiceDate <= to);
        if (portalOnly) invoiceQuery = invoiceQuery.Where(i => i.ShowInPortal);
        var invoices = await invoiceQuery.ToListAsync(ct);
        var invoiceIds = invoices.Select(i => i.Id).ToList();
        var memos = await db.Memos.Where(m => invoiceIds.Contains(m.InvoiceId) && m.MemoDate <= to).ToListAsync(ct);
        var payments = (await db.Payments.Where(p => p.ClientId == client.Id && p.Status == PaymentRecordStatus.Confirmed && p.PaymentDate <= to).ToListAsync(ct)).Where(PaymentService.Counts).ToList();

        var entries = new List<(DateOnly Date, int Order, string Type, string Ref, decimal Debit, decimal Credit)>();
        entries.AddRange(invoices.Select(i => (i.InvoiceDate, 0, "Invoice", i.Number ?? "—", i.Total, 0m)));
        entries.AddRange(memos.Select(m => (m.MemoDate, 1, m.Kind == MemoKind.Credit ? "Credit memo" : "Debit memo", m.Number,
            m.Kind == MemoKind.Debit ? m.Total : 0m, m.Kind == MemoKind.Credit ? m.Total : 0m)));
        entries.AddRange(payments.Select(p => (p.PaymentDate, 2, "Payment", string.IsNullOrWhiteSpace(p.ReceiptNumber) ? p.Reference : $"{p.Reference} (OR {p.ReceiptNumber})", 0m, p.Amount)));

        var opening = entries.Where(e => e.Date < from).Sum(e => e.Debit - e.Credit);
        var running = opening;
        var lines = new List<StatementLine>();
        foreach (var e in entries.Where(e => e.Date >= from).OrderBy(e => e.Date).ThenBy(e => e.Order).ThenBy(e => e.Ref))
        {
            running += e.Debit - e.Credit;
            lines.Add(new StatementLine(e.Date, e.Type, e.Ref, e.Debit, e.Credit, running));
        }
        return new StatementDto(client.Id, client.Name, from, to, opening, lines, running);
    }

    public async Task<string> RenderHtmlAsync(Actor actor, Guid? clientId, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        Render(await BuildAsync(actor, clientId, from, to, ct));

    public async Task<int> EmailAsync(Actor actor, Guid clientId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingIssue);
        var statement = await BuildAsync(actor, clientId, from, to, ct);
        var profile = await db.BillingProfiles.FirstOrDefaultAsync(p => p.ClientId == clientId, ct);
        var recipients = BillingProfileService.SplitEmails(profile?.BillingEmails);
        if (recipients.Count == 0)
            throw new PortalException("There is no billing email on file for this client.", 409);

        var html = Render(statement);
        foreach (var to_ in recipients)
            await email.SendAsync(to_, $"Statement of account {from:yyyy-MM-dd} to {to:yyyy-MM-dd}", html, ct);
        return recipients.Count;
    }

    public static string Render(StatementDto s)
    {
        static string M(decimal v) => v.ToString("N2", CultureInfo.InvariantCulture);
        var sb = new StringBuilder();
        sb.Append("<!doctype html><html><head><meta charset=\"utf-8\"><title>Statement of account</title><style>")
            .Append("body{font-family:Arial,sans-serif;color:#222;margin:32px}table{border-collapse:collapse;width:100%;margin-top:16px}th,td{border-bottom:1px solid #ddd;padding:6px 8px;font-size:13px;text-align:left}")
            .Append("th.r,td.r{text-align:right}</style></head><body>");
        sb.Append("<h2 style=\"margin:0\">Statement of account</h2><p>").Append(WebUtility.HtmlEncode(s.ClientName)).Append("<br>")
            .Append(s.From.ToString("yyyy-MM-dd")).Append(" to ").Append(s.To.ToString("yyyy-MM-dd")).Append("</p>");
        sb.Append("<table><tr><th>Date</th><th>Type</th><th>Reference</th><th class=\"r\">Billed</th><th class=\"r\">Paid / credited</th><th class=\"r\">Balance</th></tr>");
        sb.Append("<tr><td colspan=\"5\"><i>Balance brought forward</i></td><td class=\"r\">").Append(M(s.OpeningBalance)).Append("</td></tr>");
        foreach (var l in s.Lines)
        {
            sb.Append("<tr><td>").Append(l.Date.ToString("yyyy-MM-dd")).Append("</td><td>").Append(WebUtility.HtmlEncode(l.Type)).Append("</td><td>").Append(WebUtility.HtmlEncode(l.Reference))
                .Append("</td><td class=\"r\">").Append(l.Debit == 0 ? "" : M(l.Debit)).Append("</td><td class=\"r\">").Append(l.Credit == 0 ? "" : M(l.Credit))
                .Append("</td><td class=\"r\">").Append(M(l.Balance)).Append("</td></tr>");
        }
        sb.Append("<tr><td colspan=\"5\"><b>Balance due</b></td><td class=\"r\"><b>PHP ").Append(M(s.ClosingBalance)).Append("</b></td></tr></table>");
        sb.Append("<p style=\"color:#666;font-size:12px\">A negative balance means the client has paid more than it was billed.</p></body></html>");
        return sb.ToString();
    }

    private async Task<(Client Client, bool PortalOnly)> ResolveAsync(Actor actor, Guid? clientId, CancellationToken ct)
    {
        if (actor.IsAgency)
        {
            BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
            return (await ClientScope.ResolveAsync(db, actor, clientId, ct), false);
        }
        if (actor.ClientId is null)
            throw new PortalException("Forbidden.", 403);
        ClientScope.Require(actor, Permissions.InvoicesView);
        if (!await db.ModuleSwitches.AnyAsync(m => m.ClientId == actor.ClientId && m.Module == PortalModule.Invoicing && m.Enabled, ct))
            throw new PortalException("Invoices are not enabled for your company.", 403);
        return (await ClientScope.ResolveAsync(db, actor, null, ct), true);
    }
}
