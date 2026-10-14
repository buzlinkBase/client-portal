using System.Net;
using System.Text;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Services.Billing;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services.Operations;

public sealed record VaultAlertSettingsDto(string Emails);

public interface IVaultAlertService
{
    Task<VaultAlertSettingsDto> GetAsync(Actor actor, CancellationToken ct = default);
    Task<VaultAlertSettingsDto> SaveAsync(Actor actor, VaultAlertSettingsDto request, CancellationToken ct = default);

    /// <summary>Emails HR a digest of documents that have newly reached a warning step. Run daily by a background worker; returns how many documents were reported.</summary>
    Task<int> RunAlertsAsync(CancellationToken ct = default);
}

/// <summary>
/// Warns HR before a guard's license or clearance lapses: once when a document is 60, 30, 14 and 7 days from expiry, and once when it has expired.
/// Each step is sent once per document, and a send that fails is tried again on the next run.
/// </summary>
public sealed class VaultAlertService(IPortalDb db, IEmailSender email, TimeProvider clock) : IVaultAlertService
{
    /// <summary>Warning steps in days before expiry; 0 also covers every day after.</summary>
    public static readonly int[] Steps = [60, 30, 14, 7, 0];

    public async Task<VaultAlertSettingsDto> GetAsync(Actor actor, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.OperationsView);
        var row = await db.AgencySettings.FirstOrDefaultAsync(s => s.AgencyId == actor.AgencyId, ct);
        return new VaultAlertSettingsDto(row?.VaultAlertEmails ?? string.Empty);
    }

    public async Task<VaultAlertSettingsDto> SaveAsync(Actor actor, VaultAlertSettingsDto request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.OperationsManage);
        var emails = BillingProfileService.SplitEmails(request.Emails);
        if (emails.Any(e => !e.Contains('@') || e.Length > 254) || emails.Count > 10)
            throw new PortalException("Enter up to 10 valid email addresses, separated by commas.");

        var now = clock.GetUtcNow().UtcDateTime;
        var row = await db.AgencySettings.FirstOrDefaultAsync(s => s.AgencyId == actor.AgencyId, ct);
        if (row is null)
        {
            row = new AgencySetting { AgencyId = actor.AgencyId, CreatedAt = now };
            db.AgencySettings.Add(row);
        }
        row.VaultAlertEmails = string.Join(",", emails);
        row.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return new VaultAlertSettingsDto(row.VaultAlertEmails);
    }

    /// <summary>The smallest warning step a document has reached, or null if it is still further from expiry than the first step.</summary>
    public static int? StepFor(int daysToExpiry) => Steps.Where(s => daysToExpiry <= s).Cast<int?>().Min();

    public async Task<int> RunAlertsAsync(CancellationToken ct = default)
    {
        var today = LocalClock.Today(clock);
        var reported = 0;
        var settings = await db.AgencySettings.Where(s => s.VaultAlertEmails != "").ToListAsync(ct);

        foreach (var setting in settings)
        {
            var recipients = BillingProfileService.SplitEmails(setting.VaultAlertEmails);
            if (recipients.Count == 0)
                continue;

            var limit = today.AddDays(Steps.Max());
            var documents = await db.GuardDocuments.Where(d => d.AgencyId == setting.AgencyId && d.ExpiresOn != null && d.ExpiresOn <= limit).ToListAsync(ct);
            if (documents.Count == 0)
                continue;

            var ids = documents.Select(d => d.Id).ToList();
            var sent = (await db.ExpiryAlertLogs.Where(l => ids.Contains(l.DocumentId)).ToListAsync(ct)).Select(l => (l.DocumentId, l.ThresholdDays)).ToHashSet();
            var due = documents
                .Select(d => (Document: d, Step: StepFor(d.ExpiresOn!.Value.DayNumber - today.DayNumber)))
                .Where(x => x.Step is not null && !sent.Contains((x.Document.Id, x.Step!.Value)))
                .ToList();
            if (due.Count == 0)
                continue;

            var guards = await db.Guards.Where(g => due.Select(x => x.Document.GuardId).Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.FullName, ct);
            var clients = await db.Clients.Where(c => due.Select(x => x.Document.ClientId).Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
            var body = Digest(due.Select(x => (x.Document, guards.GetValueOrDefault(x.Document.GuardId, "—"), clients.GetValueOrDefault(x.Document.ClientId, "—"), x.Document.ExpiresOn!.Value.DayNumber - today.DayNumber)).ToList());

            try
            {
                foreach (var to in recipients)
                    await email.SendAsync(to, $"Guard documents: {due.Count} need attention", body, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Nothing is logged as sent, so the whole digest is tried again on the next run.
                _ = ex;
                continue;
            }

            var now = clock.GetUtcNow().UtcDateTime;
            foreach (var (document, step) in due)
                db.ExpiryAlertLogs.Add(new ExpiryAlertLog { AgencyId = setting.AgencyId, DocumentId = document.Id, ThresholdDays = step!.Value, SentAt = now, CreatedAt = now, UpdatedAt = now });
            await db.SaveChangesAsync(ct);
            reported += due.Count;
        }

        return reported;
    }

    private static string Digest(IReadOnlyList<(GuardDocument Document, string Guard, string Client, int Days)> items)
    {
        var sb = new StringBuilder("<p>These guard documents have reached a warning step:</p><table cellpadding=\"6\" style=\"border-collapse:collapse\">");
        sb.Append("<tr><th align=\"left\">Guard</th><th align=\"left\">Client</th><th align=\"left\">Document</th><th align=\"left\">Expires</th><th align=\"left\">Status</th></tr>");
        foreach (var (document, guard, client, days) in items.OrderBy(i => i.Days))
        {
            var status = days < 0 ? $"expired {-days} day(s) ago" : days == 0 ? "expires today" : $"expires in {days} day(s)";
            sb.Append("<tr><td>").Append(WebUtility.HtmlEncode(guard)).Append("</td><td>").Append(WebUtility.HtmlEncode(client)).Append("</td><td>")
                .Append(WebUtility.HtmlEncode(document.Title)).Append("</td><td>").Append(document.ExpiresOn!.Value.ToString("yyyy-MM-dd")).Append("</td><td>").Append(status).Append("</td></tr>");
        }
        return sb.Append("</table>").ToString();
    }
}
