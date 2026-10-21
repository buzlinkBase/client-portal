using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services.Dtr;

public interface IIngestionService
{
    Task<IngestResult> UpsertClientsAsync(IngestContext ctx, IReadOnlyList<ClientIngest> rows, CancellationToken ct = default);
    Task<IngestResult> UpsertSitesAsync(IngestContext ctx, IReadOnlyList<SiteIngest> rows, CancellationToken ct = default);
    Task<IngestResult> UpsertPostsAsync(IngestContext ctx, IReadOnlyList<PostIngest> rows, CancellationToken ct = default);
    Task<IngestResult> UpsertGuardsAsync(IngestContext ctx, IReadOnlyList<GuardIngest> rows, CancellationToken ct = default);
    Task<IngestResult> UpsertSchedulesAsync(IngestContext ctx, IReadOnlyList<ScheduleIngest> rows, CancellationToken ct = default);
    Task<IngestResult> UpsertDtrAsync(IngestContext ctx, IReadOnlyList<DtrIngest> rows, CancellationToken ct = default);

    /// <summary>
    /// Drops time logs the source no longer has (deleted or unposted there). A verified/signed-off row, or one dated inside a locked period, is
    /// refused and kept. An id the portal never received counts as removed, so sending the same removal again changes nothing.
    /// </summary>
    Task<IngestResult> RemoveDtrAsync(IngestContext ctx, IReadOnlyList<string> externalIds, CancellationToken ct = default);

    Task<IngestResult> UpsertInvoicesAsync(IngestContext ctx, IReadOnlyList<IngestInvoice> rows, CancellationToken ct = default);
}

/// <summary>
/// Accepts data pushed by an integration. Every call is a batch and every row is independent: a bad row is reported back and
/// skipped, the rest are saved. Rows are keyed by the sender's own ids, so re-sending a batch changes nothing.
/// </summary>
public sealed class IngestionService(IPortalDb db, TimeProvider clock, ITenantAccess? tenant = null) : IIngestionService
{
    public const int MaxBatch = 1000;
    private readonly AnomalyDetector _detector = AnomalyDetector.Default();

    public async Task<IngestResult> UpsertClientsAsync(IngestContext ctx, IReadOnlyList<ClientIngest> rows, CancellationToken ct = default)
    {
        EnsureBatch(rows.Count);
        var now = Now();
        var ids = rows.Select(r => r.ExternalId).ToList();
        var existing = await db.Clients.Where(c => c.AgencyId == ctx.AgencyId && c.ExternalId != null && ids.Contains(c.ExternalId)).ToDictionaryAsync(c => c.ExternalId!, ct);

        // A client made from HRIS carries HRIS's id as its own id, so it is the same client even if its ExternalId was never filled in.
        var guidIds = ids.Select(i => Guid.TryParse(i, out var g) ? g : (Guid?)null).Where(g => g is not null).Select(g => g!.Value).ToList();
        if (guidIds.Count > 0)
            foreach (var byId in await db.Clients.Where(c => c.AgencyId == ctx.AgencyId && guidIds.Contains(c.Id)).ToListAsync(ct))
            {
                var key = byId.Id.ToString("D");
                if (existing.ContainsKey(key) || !ids.Contains(key))
                    continue;
                byId.ExternalId ??= key;
                if (byId.ExternalId == key)
                    existing[key] = byId;
            }

        var codes = (await db.Clients.Where(c => c.AgencyId == ctx.AgencyId).Select(c => new { c.Id, c.Code, c.ExternalId }).ToListAsync(ct))
            .Select(c => new { c.Code, ExternalId = c.ExternalId ?? (existing.Values.Any(e => e.Id == c.Id) ? c.Id.ToString("D") : null) }).ToList();
        var errors = new List<IngestRowError>();
        var touched = new List<Client>();

        foreach (var row in rows)
        {
            var code = (row.Code ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(row.ExternalId) || code.Length == 0 || string.IsNullOrWhiteSpace(row.Name))
            {
                errors.Add(new(row.ExternalId ?? "", "ExternalId, code and name are required."));
                continue;
            }
            if (codes.Any(c => c.Code == code && c.ExternalId != row.ExternalId))
            {
                errors.Add(new(row.ExternalId, $"Client code '{code}' is already used by another client."));
                continue;
            }

            if (existing.TryGetValue(row.ExternalId, out var client))
            {
                if (client.Name != row.Name.Trim())
                    touched.Add(client);
                client.Name = row.Name.Trim();
                client.UpdatedAt = now;
                continue;
            }

            // New clients arrive switched off: the agency activates them (and invites their first admin) when ready.
            client = new Client { AgencyId = ctx.AgencyId, ExternalId = row.ExternalId, Code = code, Name = row.Name.Trim(), IsActive = false, CreatedAt = now, UpdatedAt = now };
            db.Clients.Add(client);
            ClientProvisioner.Seed(db, client, null, now);
            existing[row.ExternalId] = client;
            codes.Add(new { Code = code, ExternalId = (string?)row.ExternalId });
            touched.Add(client);
        }

        await db.SaveChangesAsync(ct);
        await TellTenantServiceAsync(touched, ct);
        return Result(rows.Count, errors);
    }

    /// <summary>
    /// Introduces new and renamed clients to Tenant Service, which holds who belongs to them. Best effort: the clients are saved here
    /// whatever happens, and activating a client (the first moment anyone is given access) introduces it again.
    /// </summary>
    private async Task TellTenantServiceAsync(IReadOnlyList<Client> clients, CancellationToken ct)
    {
        if (tenant is null)
            return;
        foreach (var client in clients)
        {
            try
            {
                await tenant.UpsertClientAsync(client.AgencyId, client.Id, client.ExternalId, client.Name, client.IsActive, ct);
            }
            catch (PortalException)
            {
                // Tenant Service is unreachable or refused; see above.
            }
        }
    }

    public async Task<IngestResult> UpsertSitesAsync(IngestContext ctx, IReadOnlyList<SiteIngest> rows, CancellationToken ct = default)
    {
        EnsureBatch(rows.Count);
        var now = Now();
        var clients = await ClientsByExternalId(ctx, rows.Select(r => r.ClientExternalId), ct);
        var ids = rows.Select(r => r.ExternalId).ToList();
        var existing = await db.Sites.Where(s => s.AgencyId == ctx.AgencyId && s.ExternalId != null && ids.Contains(s.ExternalId)).ToDictionaryAsync(s => s.ExternalId!, ct);
        var errors = new List<IngestRowError>();

        foreach (var row in rows)
        {
            var code = (row.Code ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(row.ExternalId) || code.Length == 0 || string.IsNullOrWhiteSpace(row.Name))
                errors.Add(new(row.ExternalId ?? "", "ExternalId, code and name are required."));
            else if (!clients.TryGetValue(row.ClientExternalId ?? "", out var client))
                errors.Add(new(row.ExternalId, $"Unknown client '{row.ClientExternalId}'. Send it to /ingest/clients first."));
            else if (existing.TryGetValue(row.ExternalId, out var site))
            {
                if (site.ClientId != client.Id)
                    errors.Add(new(row.ExternalId, "A site cannot move to another client."));
                else
                {
                    site.Name = row.Name.Trim();
                    site.UpdatedAt = now;
                }
            }
            else if (db.Sites.Local.Any(s => s.ClientId == client.Id && s.Code == code) || await db.Sites.AnyAsync(s => s.ClientId == client.Id && s.Code == code, ct))
                errors.Add(new(row.ExternalId, $"Site code '{code}' is already used for this client."));
            else
            {
                site = new Site { AgencyId = ctx.AgencyId, ClientId = client.Id, ExternalId = row.ExternalId, Code = code, Name = row.Name.Trim(), CreatedAt = now, UpdatedAt = now };
                db.Sites.Add(site);
                existing[row.ExternalId] = site;
            }
        }

        await db.SaveChangesAsync(ct);
        return Result(rows.Count, errors);
    }

    public async Task<IngestResult> UpsertPostsAsync(IngestContext ctx, IReadOnlyList<PostIngest> rows, CancellationToken ct = default)
    {
        EnsureBatch(rows.Count);
        var now = Now();
        var sites = await SitesByExternalId(ctx, rows.Select(r => r.SiteExternalId), ct);
        var ids = rows.Select(r => r.ExternalId).ToList();
        var existing = await db.Posts.Where(p => p.AgencyId == ctx.AgencyId && p.ExternalId != null && ids.Contains(p.ExternalId)).ToDictionaryAsync(p => p.ExternalId!, ct);
        var errors = new List<IngestRowError>();

        foreach (var row in rows)
        {
            var code = (row.Code ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(row.ExternalId) || code.Length == 0 || string.IsNullOrWhiteSpace(row.Name))
                errors.Add(new(row.ExternalId ?? "", "ExternalId, code and name are required."));
            else if (!sites.TryGetValue(row.SiteExternalId ?? "", out var site))
                errors.Add(new(row.ExternalId, $"Unknown site '{row.SiteExternalId}'. Send it to /ingest/sites first."));
            else if (existing.TryGetValue(row.ExternalId, out var post))
            {
                if (post.SiteId != site.Id)
                    errors.Add(new(row.ExternalId, "A post cannot move to another site."));
                else
                {
                    post.Name = row.Name.Trim();
                    post.Position = Clip(row.Position, 100);
                    post.UpdatedAt = now;
                }
            }
            else if (db.Posts.Local.Any(p => p.SiteId == site.Id && p.Code == code) || await db.Posts.AnyAsync(p => p.SiteId == site.Id && p.Code == code, ct))
                errors.Add(new(row.ExternalId, $"Post code '{code}' is already used at this site."));
            else
            {
                post = new Post { AgencyId = ctx.AgencyId, ClientId = site.ClientId, SiteId = site.Id, ExternalId = row.ExternalId, Code = code, Name = row.Name.Trim(), Position = Clip(row.Position, 100), CreatedAt = now, UpdatedAt = now };
                db.Posts.Add(post);
                existing[row.ExternalId] = post;
            }
        }

        await db.SaveChangesAsync(ct);
        return Result(rows.Count, errors);
    }

    public async Task<IngestResult> UpsertGuardsAsync(IngestContext ctx, IReadOnlyList<GuardIngest> rows, CancellationToken ct = default)
    {
        EnsureBatch(rows.Count);
        var now = Now();
        var clients = await ClientsByExternalId(ctx, rows.Select(r => r.ClientExternalId), ct);
        var ids = rows.Select(r => r.ExternalId).ToList();
        var existing = await db.Guards.Where(g => g.AgencyId == ctx.AgencyId && g.ExternalId != null && ids.Contains(g.ExternalId)).ToDictionaryAsync(g => g.ExternalId!, ct);
        var errors = new List<IngestRowError>();

        foreach (var row in rows)
        {
            var code = (row.Code ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(row.ExternalId) || code.Length == 0 || string.IsNullOrWhiteSpace(row.FullName))
                errors.Add(new(row.ExternalId ?? "", "ExternalId, code and full name are required."));
            else if (!clients.TryGetValue(row.ClientExternalId ?? "", out var client))
                errors.Add(new(row.ExternalId, $"Unknown client '{row.ClientExternalId}'."));
            else if (existing.TryGetValue(row.ExternalId, out var guard))
            {
                // A guard can be redeployed to another client; their history stays on the records already written.
                guard.ClientId = client.Id;
                guard.FullName = row.FullName.Trim();
                guard.UpdatedAt = now;
            }
            else if (db.Guards.Local.Any(g => g.ClientId == client.Id && g.Code == code) || await db.Guards.AnyAsync(g => g.ClientId == client.Id && g.Code == code, ct))
                errors.Add(new(row.ExternalId, $"Guard code '{code}' is already used for this client."));
            else
            {
                guard = new Guard { AgencyId = ctx.AgencyId, ClientId = client.Id, ExternalId = row.ExternalId, Code = code, FullName = row.FullName.Trim(), CreatedAt = now, UpdatedAt = now };
                db.Guards.Add(guard);
                existing[row.ExternalId] = guard;
            }
        }

        await db.SaveChangesAsync(ct);
        return Result(rows.Count, errors);
    }

    public async Task<IngestResult> UpsertSchedulesAsync(IngestContext ctx, IReadOnlyList<ScheduleIngest> rows, CancellationToken ct = default)
    {
        EnsureBatch(rows.Count);
        var now = Now();
        var postIds = rows.Select(r => r.PostExternalId).Distinct().ToList();
        var posts = await db.Posts.Where(p => p.AgencyId == ctx.AgencyId && p.ExternalId != null && postIds.Contains(p.ExternalId)).ToDictionaryAsync(p => p.ExternalId!, ct);
        var internalIds = posts.Values.Select(p => p.Id).ToList();
        var existing = await db.ScheduledShifts.Where(s => internalIds.Contains(s.PostId)).ToListAsync(ct);
        var errors = new List<IngestRowError>();

        foreach (var row in rows)
        {
            var shift = (row.ShiftName ?? string.Empty).Trim();
            if (!posts.TryGetValue(row.PostExternalId ?? "", out var post))
                errors.Add(new(row.PostExternalId ?? "", "Unknown post."));
            else if (shift.Length == 0 || row.RequiredHeadcount < 0)
                errors.Add(new(row.PostExternalId!, "Shift name is required and headcount cannot be negative."));
            else
            {
                var current = existing.FirstOrDefault(s => s.PostId == post.Id && s.WorkDate == row.WorkDate && s.ShiftName == shift);
                if (current is null)
                {
                    current = new ScheduledShift
                    {
                        AgencyId = ctx.AgencyId, ClientId = post.ClientId, SiteId = post.SiteId, PostId = post.Id,
                        WorkDate = row.WorkDate, ShiftName = shift, CreatedAt = now,
                    };
                    db.ScheduledShifts.Add(current);
                    existing.Add(current);
                }
                current.RequiredHeadcount = row.RequiredHeadcount;
                current.Source = ctx.SourceName;
                current.UpdatedAt = now;
            }
        }

        await db.SaveChangesAsync(ct);
        return Result(rows.Count, errors);
    }

    public async Task<IngestResult> UpsertDtrAsync(IngestContext ctx, IReadOnlyList<DtrIngest> rows, CancellationToken ct = default)
    {
        EnsureBatch(rows.Count);
        var now = Now();
        var clients = await ClientsByExternalId(ctx, rows.Select(r => r.ClientExternalId), ct);
        var sites = await SitesByExternalId(ctx, rows.Select(r => r.SiteExternalId), ct);
        var postKeys = rows.Select(r => r.PostExternalId).Distinct().ToList();
        var posts = await db.Posts.Where(p => p.AgencyId == ctx.AgencyId && p.ExternalId != null && postKeys.Contains(p.ExternalId)).ToDictionaryAsync(p => p.ExternalId!, ct);
        var guardKeys = rows.Select(r => r.GuardExternalId).Distinct().ToList();
        var guards = await db.Guards.Where(g => g.AgencyId == ctx.AgencyId && g.ExternalId != null && guardKeys.Contains(g.ExternalId)).ToDictionaryAsync(g => g.ExternalId!, ct);

        var rowIds = rows.Select(r => r.ExternalId).ToList();
        var existing = await db.DtrRecords.Include(r => r.Punches).Include(r => r.Anomalies)
            .Where(r => r.AgencyId == ctx.AgencyId && r.Source == ctx.SourceName && rowIds.Contains(r.ExternalId))
            .ToDictionaryAsync(r => r.ExternalId, ct);

        var clientIds = clients.Values.Select(c => c.Id).ToList();
        var periods = await db.DtrPeriods.Where(p => clientIds.Contains(p.ClientId)).ToListAsync(ct);
        var errors = new List<IngestRowError>();

        foreach (var row in rows)
        {
            var problem = Validate(row, clients, sites, posts, guards, periods, existing);
            if (problem is not null)
            {
                errors.Add(new(row.ExternalId ?? "", problem));
                continue;
            }

            var client = clients[row.ClientExternalId];
            var site = sites[row.SiteExternalId];
            if (!existing.TryGetValue(row.ExternalId, out var record))
            {
                record = new DtrRecord { AgencyId = ctx.AgencyId, Source = ctx.SourceName, ExternalId = row.ExternalId, CreatedAt = now };
                db.DtrRecords.Add(record);
                existing[row.ExternalId] = record;
            }
            else
            {
                db.DtrPunches.RemoveRange(record.Punches);
                db.DtrAnomalies.RemoveRange(record.Anomalies);
                record.Punches = [];
                record.Anomalies = [];
            }

            record.ClientId = client.Id;
            record.SiteId = site.Id;
            record.PostId = posts[row.PostExternalId].Id;
            record.GuardId = guards[row.GuardExternalId].Id;
            record.WorkDate = row.WorkDate;
            record.ShiftName = row.ShiftName.Trim();
            record.TimeIn = row.TimeIn;
            record.TimeOut = row.TimeOut;
            record.BreakMinutes = row.BreakMinutes;
            record.LateMinutes = row.LateMinutes;
            record.UndertimeMinutes = row.UndertimeMinutes;
            record.RegularHours = row.RegularHours;
            record.OvertimeHours = row.OvertimeHours;
            record.NightDiffHours = row.NightDiffHours;
            record.HolidayHours = row.HolidayHours;
            record.OvertimeApproved = row.OvertimeApproved;
            record.DayType = Clip(row.DayType, 30) ?? DtrDayTypes.Regular;
            record.RestDayHours = row.RestDayHours;
            record.LegalHolidayHours = row.LegalHolidayHours;
            record.SpecialHolidayHours = row.SpecialHolidayHours;
            record.HolidayOvertimeHours = row.HolidayOvertimeHours;
            record.Absent = row.Absent;
            record.LeaveHours = row.LeaveHours;
            record.LeaveType = Clip(row.LeaveType, 100);
            record.LeavePaid = row.LeavePaid;
            record.ScheduledStart = row.ScheduledStart;
            record.ScheduledEnd = row.ScheduledEnd;
            record.ShiftKind = row.ShiftKind?.Trim().ToLowerInvariant() switch
            {
                "night" => "Night",
                "day" => "Day",
                _ => null,
            };
            record.DeploymentRole = Clip(row.DeploymentRole, 30);
            record.EventTag = Clip(row.EventTag, 200);
            record.Status = DtrStatus.Pending;
            record.UpdatedAt = now;

            // Children are added through their own sets: a new entity with a preset key, attached to an already-tracked
            // parent via its navigation, would be treated as existing and make SaveChanges fail with a concurrency error.
            foreach (var punch in row.Punches ?? [])
            {
                var child = new DtrPunch { AgencyId = ctx.AgencyId, DtrRecordId = record.Id, At = punch.At, Kind = punch.Kind.Trim().ToLowerInvariant(), CreatedAt = now, UpdatedAt = now };
                db.DtrPunches.Add(child); // relationship fix-up also lists it in record.Punches
            }
            foreach (var (type, detail) in _detector.Detect(record))
            {
                var child = new DtrAnomaly { AgencyId = ctx.AgencyId, DtrRecordId = record.Id, Type = type, Detail = detail, CreatedAt = now, UpdatedAt = now };
                db.DtrAnomalies.Add(child); // relationship fix-up also lists it in record.Anomalies
            }
        }

        await db.SaveChangesAsync(ct);
        return Result(rows.Count, errors);
    }

    public async Task<IngestResult> RemoveDtrAsync(IngestContext ctx, IReadOnlyList<string> externalIds, CancellationToken ct = default)
    {
        EnsureBatch(externalIds.Count);
        var ids = externalIds.Where(i => !string.IsNullOrWhiteSpace(i)).Distinct().ToList();
        var records = await db.DtrRecords
            .Where(r => r.AgencyId == ctx.AgencyId && r.Source == ctx.SourceName && ids.Contains(r.ExternalId))
            .ToListAsync(ct);
        var clientIds = records.Select(r => r.ClientId).Distinct().ToList();
        var periods = await db.DtrPeriods.Where(p => clientIds.Contains(p.ClientId)).ToListAsync(ct);
        var errors = new List<IngestRowError>();
        var removable = new List<DtrRecord>();

        foreach (var record in records)
        {
            if (record.Status != DtrStatus.Pending)
                errors.Add(new(record.ExternalId, "This record is verified and locked; it can no longer be changed."));
            else if (InLockedPeriod(periods, record.ClientId, record.SiteId, record.WorkDate))
                errors.Add(new(record.ExternalId, "This date falls in a period that was already verified and locked."));
            else
                removable.Add(record);
        }

        if (removable.Count > 0)
        {
            var removeIds = removable.Select(r => r.Id).ToList();
            db.DtrPunches.RemoveRange(await db.DtrPunches.Where(p => removeIds.Contains(p.DtrRecordId)).ToListAsync(ct));
            db.DtrAnomalies.RemoveRange(await db.DtrAnomalies.Where(a => removeIds.Contains(a.DtrRecordId)).ToListAsync(ct));
            // A client's comment on a line that no longer exists has nothing left to point at.
            db.DtrFlags.RemoveRange(await db.DtrFlags.Where(f => removeIds.Contains(f.DtrRecordId)).ToListAsync(ct));
            db.DtrRecords.RemoveRange(removable);
            await db.SaveChangesAsync(ct);
        }

        // Blank ids are refused (and counted) like any other bad row.
        errors.AddRange(externalIds.Where(string.IsNullOrWhiteSpace).Select(_ => new IngestRowError("", "ExternalId is required.")));
        return Result(externalIds.Count, errors);
    }

    private static bool InLockedPeriod(List<DtrPeriod> periods, Guid clientId, Guid siteId, DateOnly workDate) =>
        periods.Any(p => p.ClientId == clientId && (p.SiteId is null || p.SiteId == siteId) && workDate >= p.From && workDate <= p.To);

    /// <summary>
    /// Invoices made by another billing system. They are recorded as drafts and go through the same review and approval as an uploaded
    /// invoice, then are tracked, paid and reported like any other. By default they are kept as records (the other system already
    /// delivered them) unless the row says otherwise.
    /// </summary>
    public async Task<IngestResult> UpsertInvoicesAsync(IngestContext ctx, IReadOnlyList<IngestInvoice> rows, CancellationToken ct = default)
    {
        EnsureBatch(rows.Count);
        var now = Now();
        var clients = await ClientsByExternalId(ctx, rows.Select(r => r.ClientExternalId), ct);
        var clientIds = clients.Values.Select(c => c.Id).ToList();
        var profiles = await db.BillingProfiles.Where(p => clientIds.Contains(p.ClientId)).ToDictionaryAsync(p => p.ClientId, ct);
        var externalIds = rows.Select(r => r.ExternalId).ToList();
        var existing = await db.Invoices.Include(i => i.Lines)
            .Where(i => i.AgencyId == ctx.AgencyId && i.ExternalSource == ctx.SourceName && i.ExternalId != null && externalIds.Contains(i.ExternalId))
            .ToDictionaryAsync(i => i.ExternalId!, ct);
        var errors = new List<IngestRowError>();

        foreach (var row in rows)
        {
            var number = (row.Number ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(row.ExternalId) || number.Length is 0 or > 60)
                errors.Add(new(row.ExternalId ?? "", "ExternalId and a number of up to 60 characters are required."));
            else if (!clients.TryGetValue(row.ClientExternalId ?? "", out var client))
                errors.Add(new(row.ExternalId, $"Unknown client '{row.ClientExternalId}'."));
            else if (row.Subtotal <= 0 || row.VatAmount < 0)
                errors.Add(new(row.ExternalId, "The amount before VAT must be more than zero and VAT cannot be negative."));
            else if (row.DueDate < row.InvoiceDate || row.PeriodTo < row.PeriodFrom)
                errors.Add(new(row.ExternalId, "Check the invoice, due and period dates."));
            else if (await NumberTakenAsync(ctx.AgencyId, number, existing.GetValueOrDefault(row.ExternalId)?.Id, ct))
                errors.Add(new(row.ExternalId, $"Invoice number '{number}' is already recorded."));
            else
            {
                profiles.TryGetValue(client.Id, out var profile);
                existing.TryGetValue(row.ExternalId, out var invoice);
                if (invoice is { Status: not (InvoiceStatus.Draft or InvoiceStatus.ForReview) })
                {
                    errors.Add(new(row.ExternalId, "This invoice is already approved and locked; it can no longer be changed."));
                    continue;
                }

                if (invoice is null)
                {
                    invoice = new Invoice
                    {
                        AgencyId = ctx.AgencyId, ClientId = client.Id, Source = InvoiceSource.External, Status = InvoiceStatus.Draft, ExternalSource = ctx.SourceName,
                        ExternalId = row.ExternalId, CreatedBy = ctx.SourceName, CreatedAt = now,
                    };
                    db.Invoices.Add(invoice);
                    existing[row.ExternalId] = invoice;
                }
                else
                {
                    db.InvoiceLines.RemoveRange(invoice.Lines);
                    invoice.Lines = [];
                    invoice.Status = InvoiceStatus.Draft;
                }

                invoice.Number = number;
                invoice.InvoiceDate = row.InvoiceDate;
                invoice.DueDate = row.DueDate;
                invoice.PeriodFrom = row.PeriodFrom;
                invoice.PeriodTo = row.PeriodTo;
                invoice.Subtotal = row.Subtotal;
                invoice.VatAmount = row.VatAmount;
                invoice.Total = row.Subtotal + row.VatAmount;
                invoice.WithholdingExpected = Math.Round(row.Subtotal * (profile?.WithholdingRate ?? 0), 2, MidpointRounding.AwayFromZero);
                invoice.Delivery = row.Delivery ?? DeliveryMode.RecordOnly;
                invoice.ShowInPortal = row.ShowInPortal ?? profile?.ShowInPortalByDefault ?? true;
                invoice.Notes = row.Notes?.Trim();
                invoice.UpdatedAt = now;

                var lines = (row.Lines is { Count: > 0 } ? row.Lines : [new IngestInvoiceLine($"Invoice {number}", 1, row.Subtotal, row.Subtotal)]).ToList();
                var order = 0;
                foreach (var line in lines)
                {
                    db.InvoiceLines.Add(new InvoiceLine
                    {
                        AgencyId = ctx.AgencyId, InvoiceId = invoice.Id, SortOrder = order++, Kind = InvoiceLineKind.Regular, Description = line.Description.Trim(),
                        Quantity = line.Quantity, UnitRate = line.UnitRate, Amount = line.Amount, CreatedAt = now, UpdatedAt = now,
                    });
                }
            }
        }

        await db.SaveChangesAsync(ct);
        return Result(rows.Count, errors);
    }

    private async Task<bool> NumberTakenAsync(Guid agencyId, string number, Guid? ownId, CancellationToken ct) =>
        db.Invoices.Local.Any(i => i.AgencyId == agencyId && i.Number == number && i.Id != ownId)
        || await db.Invoices.AnyAsync(i => i.AgencyId == agencyId && i.Number == number && i.Id != ownId, ct);

    private static string? Validate(
        DtrIngest row,
        Dictionary<string, Client> clients,
        Dictionary<string, Site> sites,
        Dictionary<string, Post> posts,
        Dictionary<string, Guard> guards,
        List<DtrPeriod> periods,
        Dictionary<string, DtrRecord> existing)
    {
        if (string.IsNullOrWhiteSpace(row.ExternalId))
            return "ExternalId is required.";
        if (string.IsNullOrWhiteSpace(row.ShiftName))
            return "Shift name is required.";
        if (row.RegularHours < 0 || row.OvertimeHours < 0 || row.NightDiffHours < 0 || row.HolidayHours < 0
            || row.RestDayHours < 0 || row.LegalHolidayHours < 0 || row.SpecialHolidayHours < 0 || row.HolidayOvertimeHours < 0 || row.LeaveHours < 0
            || row.BreakMinutes < 0 || row.LateMinutes < 0 || row.UndertimeMinutes < 0)
            return "Hours and minutes cannot be negative.";
        if (row.Absent && (row.TimeIn is not null || row.TimeOut is not null))
            return "An absent day cannot have a time-in or time-out.";
        if (row.TimeIn is not null && row.TimeOut is not null && row.TimeOut < row.TimeIn)
            return "Time-out is before time-in.";
        if (!clients.TryGetValue(row.ClientExternalId ?? "", out var client))
            return $"Unknown client '{row.ClientExternalId}'.";
        if (!sites.TryGetValue(row.SiteExternalId ?? "", out var site) || site.ClientId != client.Id)
            return $"Unknown site '{row.SiteExternalId}' for this client.";
        if (!posts.TryGetValue(row.PostExternalId ?? "", out var post) || post.SiteId != site.Id)
            return $"Unknown post '{row.PostExternalId}' at this site.";
        if (!guards.ContainsKey(row.GuardExternalId ?? ""))
            return $"Unknown guard '{row.GuardExternalId}'.";

        if (existing.TryGetValue(row.ExternalId, out var current) && current.Status != DtrStatus.Pending)
            return "This record is verified and locked; it can no longer be changed.";
        if (InLockedPeriod(periods, client.Id, site.Id, row.WorkDate))
            return "This date falls in a period that was already verified and locked.";
        return null;
    }

    private async Task<Dictionary<string, Client>> ClientsByExternalId(IngestContext ctx, IEnumerable<string> keys, CancellationToken ct)
    {
        var list = keys.Where(k => !string.IsNullOrEmpty(k)).Distinct().ToList();
        return await db.Clients.Where(c => c.AgencyId == ctx.AgencyId && c.ExternalId != null && list.Contains(c.ExternalId)).ToDictionaryAsync(c => c.ExternalId!, ct);
    }

    private async Task<Dictionary<string, Site>> SitesByExternalId(IngestContext ctx, IEnumerable<string> keys, CancellationToken ct)
    {
        var list = keys.Where(k => !string.IsNullOrEmpty(k)).Distinct().ToList();
        return await db.Sites.Where(s => s.AgencyId == ctx.AgencyId && s.ExternalId != null && list.Contains(s.ExternalId)).ToDictionaryAsync(s => s.ExternalId!, ct);
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private static string? Clip(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().Length <= max ? value.Trim() : value.Trim()[..max];

    private static void EnsureBatch(int count)
    {
        if (count == 0)
            throw new PortalException("The batch is empty.");
        if (count > MaxBatch)
            throw new PortalException($"A batch can hold at most {MaxBatch} rows.", 413);
    }

    private static IngestResult Result(int total, List<IngestRowError> errors) => new(total - errors.Count, errors.Count, errors);
}
