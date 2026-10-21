using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services.Billing.Formats;

public interface IBillingFormatService
{
    FormatCatalogDto Catalog();
    Task<IReadOnlyList<BillingFormatSummaryDto>> ListAsync(Actor actor, CancellationToken ct = default);
    Task<BillingFormatDto> GetAsync(Actor actor, Guid id, CancellationToken ct = default);
    Task<BillingFormatDto> CreateAsync(Actor actor, BillingFormatRequest request, CancellationToken ct = default);
    Task<BillingFormatDto> UpdateAsync(Actor actor, Guid id, BillingFormatRequest request, CancellationToken ct = default);
    Task<BillingFormatDto> CloneAsync(Actor actor, Guid id, CloneFormatRequest request, CancellationToken ct = default);
    Task<BillingFormatDto> SetActiveAsync(Actor actor, Guid id, bool active, CancellationToken ct = default);
}

/// <summary>
/// An agency's billing formats. Saving a change bumps the version; invoices already prepared keep a copy of the settings they used.
/// A format in use by an active arrangement cannot be switched off. Every agency has the built-in formats (<see cref="FormatPresets"/>), made the first
/// time its formats are read and kept in line with the code; they cannot be edited, only copied into a custom format.
/// </summary>
public sealed class BillingFormatService(IPortalDb db, IActivityRecorder activity, TimeProvider clock) : IBillingFormatService
{
    private const string SystemActor = "System";

    public FormatCatalogDto Catalog() => new(SectionTypes.All);

    public async Task<IReadOnlyList<BillingFormatSummaryDto>> ListAsync(Actor actor, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        await EnsureBuiltInsAsync(actor.AgencyId, ct);
        var formats = await db.BillingFormats.Where(f => f.AgencyId == actor.AgencyId).OrderByDescending(f => f.IsActive).ThenBy(f => f.Name).ToListAsync(ct);
        var usage = await UsageAsync(actor.AgencyId, ct);
        return formats.Select(f => new BillingFormatSummaryDto(f.Id, f.Name, f.Description, f.Method, f.Version, f.IsActive, f.PresetKey != null, usage.GetValueOrDefault(f.Id), f.UpdatedAt)).ToList();
    }

    public async Task<BillingFormatDto> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        await EnsureBuiltInsAsync(actor.AgencyId, ct);
        var format = await LoadAsync(actor, id, ct);
        return Map(format, (await UsageAsync(actor.AgencyId, ct)).GetValueOrDefault(id));
    }

    public async Task<BillingFormatDto> CreateAsync(Actor actor, BillingFormatRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var now = Now();
        var format = new BillingFormat { AgencyId = actor.AgencyId, CreatedAt = now };
        await ApplyAsync(actor, format, request, now, ct);
        db.BillingFormats.Add(format);
        activity.Record(actor.AgencyId, Guid.Empty, actor.UserId, "billing.format-created", "billing-format", format.Name, entityId: format.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return Map(format, 0);
    }

    public async Task<BillingFormatDto> UpdateAsync(Actor actor, Guid id, BillingFormatRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var format = await LoadAsync(actor, id, ct);
        if (format.PresetKey != null)
            throw new PortalException("Built-in formats can't be changed. Copy it to make your own.", 409);
        var now = Now();
        await ApplyAsync(actor, format, request, now, ct);
        format.Version++;
        activity.Record(actor.AgencyId, Guid.Empty, actor.UserId, "billing.format-updated", "billing-format", $"{format.Name} v{format.Version}", entityId: format.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return Map(format, (await UsageAsync(actor.AgencyId, ct)).GetValueOrDefault(id));
    }

    public async Task<BillingFormatDto> CloneAsync(Actor actor, Guid id, CloneFormatRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var source = await LoadAsync(actor, id, ct);
        var name = (request.Name ?? string.Empty).Trim();
        if (name.Length is 0 or > 100)
            throw new PortalException("Enter a name of up to 100 characters.");
        if (await db.BillingFormats.AnyAsync(f => f.AgencyId == actor.AgencyId && f.Name == name, ct))
            throw new PortalException($"A format named '{name}' already exists.", 409);

        var now = Now();
        var copy = new BillingFormat
        {
            AgencyId = actor.AgencyId, Name = name, Description = source.Description, Title = source.Title, Method = source.Method, Inclusive = source.Inclusive,
            CutoffsPerMonth = source.CutoffsPerMonth, DaysPerMonth = source.DaysPerMonth, HoursPerDay = source.HoursPerDay, RegularHoursPerDay = source.RegularHoursPerDay,
            OvertimeMultiplier = source.OvertimeMultiplier, HolidayMultiplier = source.HolidayMultiplier, NightDiffRate = source.NightDiffRate,
            AgencyFeeMode = source.AgencyFeeMode, AgencyFeeRate = source.AgencyFeeRate, VatBase = source.VatBase, VatRate = source.VatRate,
            WithholdingBase = source.WithholdingBase, WithholdingRate = source.WithholdingRate, Rounding = source.Rounding, SectionsJson = source.SectionsJson,
            SignatoriesJson = source.SignatoriesJson, TerminologyJson = source.TerminologyJson, PresetKey = null, UpdatedBy = actor.Name,
            CreatedAt = now, UpdatedAt = now,
        };
        db.BillingFormats.Add(copy);
        activity.Record(actor.AgencyId, Guid.Empty, actor.UserId, "billing.format-created", "billing-format", $"{name} (copy of {source.Name})", entityId: copy.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return Map(copy, 0);
    }

    public async Task<BillingFormatDto> SetActiveAsync(Actor actor, Guid id, bool active, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var format = await LoadAsync(actor, id, ct);
        if (!active && await db.Arrangements.AnyAsync(a => a.BillingFormatId == id && a.IsActive, ct))
            throw new PortalException("Active arrangements use this format. Move them to another format first.", 409);

        format.IsActive = active;
        format.UpdatedAt = Now();
        format.UpdatedBy = actor.Name;
        activity.Record(actor.AgencyId, Guid.Empty, actor.UserId, active ? "billing.format-activated" : "billing.format-deactivated", "billing-format", format.Name, entityId: format.Id, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return Map(format, (await UsageAsync(actor.AgencyId, ct)).GetValueOrDefault(id));
    }

    // ---- helpers -------------------------------------------------------------------------------------------------

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    /// <summary>
    /// Makes sure the agency has one format per preset, set exactly as the preset says. A built-in whose preset changed in the code is brought in line
    /// and its version bumped (invoices already prepared keep their own copy). Switching a built-in off is the agency's choice and is left alone.
    /// </summary>
    private async Task EnsureBuiltInsAsync(Guid agencyId, CancellationToken ct)
    {
        var stored = await db.BillingFormats.Where(f => f.AgencyId == agencyId && f.PresetKey != null).OrderBy(f => f.CreatedAt).ToListAsync(ct);
        var changed = false;

        // One built-in per preset: extra copies of a preset, and formats of a preset no longer in the code, become custom formats.
        foreach (var format in stored.GroupBy(f => f.PresetKey).SelectMany(g => FormatPresets.Find(g.Key!) is null ? g : g.Skip(1)))
        {
            format.PresetKey = null;
            changed = true;
        }

        var now = Now();
        foreach (var preset in FormatPresets.All)
        {
            var format = stored.FirstOrDefault(f => f.PresetKey == preset.Key);
            if (format is null)
            {
                db.BillingFormats.Add(preset.ToFormat(agencyId, await UniqueNameAsync(agencyId, preset.Name, ct), SystemActor, now));
                changed = true;
            }
            else if (preset.ApplyTo(format))
            {
                format.Version++;
                format.UpdatedAt = now;
                format.UpdatedBy = SystemActor;
                changed = true;
            }
        }

        if (!changed)
            return;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Another request made the built-ins a moment ago and the unique (agency, preset) index refused ours; theirs are the built-ins.
            db.ResetTracking();
        }
    }

    private async Task<BillingFormat> LoadAsync(Actor actor, Guid id, CancellationToken ct) =>
        await db.BillingFormats.FirstOrDefaultAsync(f => f.Id == id && f.AgencyId == actor.AgencyId, ct) ?? throw new PortalException("Billing format not found.", 404);

    private async Task<Dictionary<Guid, int>> UsageAsync(Guid agencyId, CancellationToken ct) =>
        await db.Arrangements.Where(a => a.AgencyId == agencyId && a.IsActive).GroupBy(a => a.BillingFormatId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);

    private async Task<string> UniqueNameAsync(Guid agencyId, string name, CancellationToken ct)
    {
        var candidate = name;
        for (var i = 2; await db.BillingFormats.AnyAsync(f => f.AgencyId == agencyId && f.Name == candidate, ct); i++)
            candidate = $"{name} ({i})";
        return candidate;
    }

    private async Task ApplyAsync(Actor actor, BillingFormat f, BillingFormatRequest r, DateTime now, CancellationToken ct)
    {
        var name = (r.Name ?? string.Empty).Trim();
        if (name.Length is 0 or > 100)
            throw new PortalException("Enter a name of up to 100 characters.");
        if (await db.BillingFormats.AnyAsync(x => x.AgencyId == actor.AgencyId && x.Name == name && x.Id != f.Id, ct))
            throw new PortalException($"A format named '{name}' already exists.", 409);
        if (string.IsNullOrWhiteSpace(r.Title) || r.Title.Trim().Length > 120)
            throw new PortalException("Enter the document heading (up to 120 characters).");
        ValidateNumbers(r);

        f.Name = name;
        f.Description = string.IsNullOrWhiteSpace(r.Description) ? null : r.Description.Trim()[..Math.Min(r.Description.Trim().Length, 1000)];
        f.Title = r.Title.Trim();
        f.Method = r.Method;
        f.Inclusive = r.Inclusive;
        f.CutoffsPerMonth = r.CutoffsPerMonth;
        f.DaysPerMonth = r.DaysPerMonth;
        f.HoursPerDay = r.HoursPerDay;
        f.RegularHoursPerDay = r.RegularHoursPerDay;
        f.OvertimeMultiplier = r.OvertimeMultiplier;
        f.HolidayMultiplier = r.HolidayMultiplier;
        f.NightDiffRate = r.NightDiffRate;
        f.AgencyFeeMode = r.AgencyFeeMode;
        f.AgencyFeeRate = r.AgencyFeeMode == AgencyFeeMode.PercentOfBase ? r.AgencyFeeRate : 0;
        f.VatBase = r.VatBase;
        f.VatRate = r.VatRate;
        f.WithholdingBase = r.WithholdingBase;
        f.WithholdingRate = r.WithholdingRate;
        f.Rounding = r.Rounding;
        f.SectionsJson = FormatDocument.Write(FormatDocument.ValidateSections(r.Sections));
        f.SignatoriesJson = FormatDocument.Write(FormatDocument.ValidateSignatories(r.Signatories));
        var terms = FormatDocument.ValidateTerminology(r.Terminology);
        f.TerminologyJson = terms.Count == 0 ? null : FormatDocument.Write(terms);
        f.UpdatedBy = actor.Name;
        f.UpdatedAt = now;
    }

    private static void ValidateNumbers(BillingFormatRequest r)
    {
        if (r.CutoffsPerMonth is < 1 or > 4)
            throw new PortalException("Cutoffs per month must be 1 to 4.");
        if (r.DaysPerMonth is < 1 or > 31)
            throw new PortalException("Days per month must be 1 to 31.");
        if (r.HoursPerDay is <= 0 or > 24 || r.RegularHoursPerDay < 0 || r.RegularHoursPerDay > r.HoursPerDay)
            throw new PortalException("Hours per day must be 1 to 24, and regular hours per day cannot be more than that.");
        if (r.OvertimeMultiplier is < 0 or > 5 || r.HolidayMultiplier is < 0 or > 5 || r.NightDiffRate is < 0 or > 2)
            throw new PortalException("Check the overtime and holiday multipliers and the night-differential rate.");
        if (r.AgencyFeeMode == AgencyFeeMode.PercentOfBase && r.AgencyFeeRate is <= 0 or > 1)
            throw new PortalException("Enter the agency fee as a fraction between 0 and 1 (0.17 = 17%).");
        if (r.VatRate is < 0 or > 0.5m || r.WithholdingRate is < 0 or > 0.5m)
            throw new PortalException("VAT and withholding must be between 0% and 50%.");
    }

    public static BillingFormatDto Map(BillingFormat f, int usedBy) => new(
        f.Id, f.Name, f.Description, f.Title, f.Method, f.Inclusive, f.CutoffsPerMonth, f.DaysPerMonth, f.HoursPerDay, f.RegularHoursPerDay, f.OvertimeMultiplier,
        f.HolidayMultiplier, f.NightDiffRate, f.AgencyFeeMode, f.AgencyFeeRate, f.VatBase, f.VatRate, f.WithholdingBase, f.WithholdingRate, f.Rounding,
        FormatDocument.ReadSections(f.SectionsJson), FormatDocument.ReadSignatories(f.SignatoriesJson), FormatDocument.ReadTerminology(f.TerminologyJson),
        f.PresetKey, f.PresetKey != null, f.Version, f.IsActive, usedBy, f.UpdatedAt, f.UpdatedBy);
}
