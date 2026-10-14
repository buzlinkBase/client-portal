using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Services.Dtr;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services.Billing;

public static class BillingGuard
{
    /// <summary>Agency staff must hold the named billing permission. Client users never pass.</summary>
    public static void RequireAgency(Actor actor, string permission)
    {
        if (!actor.AgencyCan(permission))
            throw new PortalException($"Missing permission '{permission}'.", 403);
    }
}

public interface IBillingProfileService
{
    Task<BillingProfileDto> GetAsync(Actor actor, Guid? clientId, CancellationToken ct = default);
    Task<BillingProfileDto> SaveAsync(Actor actor, Guid? clientId, BillingProfileDto request, CancellationToken ct = default);
    Task<IReadOnlyList<RateDto>> ListRatesAsync(Actor actor, Guid? clientId, CancellationToken ct = default);
    Task<RateDto> AddRateAsync(Actor actor, Guid? clientId, RateRequest request, CancellationToken ct = default);
}

public sealed class BillingProfileService(IPortalDb db, IActivityRecorder activity, TimeProvider clock) : IBillingProfileService
{
    public async Task<BillingProfileDto> GetAsync(Actor actor, Guid? clientId, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        var profile = await db.BillingProfiles.FirstOrDefaultAsync(p => p.ClientId == client.Id, ct)
                      ?? new ClientBillingProfile { ClientId = client.Id, LegalName = client.Name };
        return Map(profile);
    }

    public async Task<BillingProfileDto> SaveAsync(Actor actor, Guid? clientId, BillingProfileDto request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        Validate(request);

        var now = clock.GetUtcNow().UtcDateTime;
        var profile = await db.BillingProfiles.FirstOrDefaultAsync(p => p.ClientId == client.Id, ct);
        if (profile is null)
        {
            profile = new ClientBillingProfile { AgencyId = client.AgencyId, ClientId = client.Id, CreatedAt = now };
            db.BillingProfiles.Add(profile);
        }

        profile.LegalName = request.LegalName.Trim();
        profile.Address = request.Address.Trim();
        profile.Tin = request.Tin.Trim();
        profile.BillingEmails = string.Join(",", SplitEmails(request.BillingEmails));
        profile.PaymentTermsDays = request.PaymentTermsDays;
        profile.Cycle = request.Cycle;
        profile.DefaultSource = request.DefaultSource;
        profile.DefaultDelivery = request.DefaultDelivery;
        profile.ShowInPortalByDefault = request.ShowInPortalByDefault;
        profile.ApprovedOnlySending = request.ApprovedOnlySending;
        profile.AttachDtrSummary = request.AttachDtrSummary;
        profile.RequireClientSignOff = request.RequireClientSignOff;
        profile.VatRate = request.VatRate;
        profile.WithholdingRate = request.WithholdingRate;
        profile.OvertimeMultiplier = request.OvertimeMultiplier;
        profile.NightDiffPremium = request.NightDiffPremium;
        profile.HolidayPremium = request.HolidayPremium;
        profile.PaymentInstructions = string.IsNullOrWhiteSpace(request.PaymentInstructions) ? null : request.PaymentInstructions.Trim();
        profile.UpdatedAt = now;

        activity.Record(client.AgencyId, client.Id, actor.UserId, "billing.profile-saved", "billing-profile", client.Code);
        await db.SaveChangesAsync(ct);
        return Map(profile);
    }

    public async Task<IReadOnlyList<RateDto>> ListRatesAsync(Actor actor, Guid? clientId, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingView);
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        var rates = await db.ContractRates.Where(r => r.ClientId == client.Id).OrderByDescending(r => r.EffectiveFrom).ThenByDescending(r => r.CreatedAt).ToListAsync(ct);
        var siteIds = rates.Where(r => r.SiteId != null).Select(r => r.SiteId!.Value).Distinct().ToList();
        var sites = await db.Sites.Where(s => siteIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        return rates.Select(r => Map(r, r.SiteId is { } id ? sites.GetValueOrDefault(id) : null)).ToList();
    }

    public async Task<RateDto> AddRateAsync(Actor actor, Guid? clientId, RateRequest request, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.BillingManage);
        var client = await ClientScope.ResolveAsync(db, actor, clientId, ct);
        if (request.Amount <= 0)
            throw new PortalException("The rate must be more than zero.");
        if (request.HoursPerDay is <= 0 or > 24 || request.DaysPerMonth is <= 0 or > 31)
            throw new PortalException("Hours per day must be 1-24 and days per month 1-31.");

        string? siteName = null;
        if (request.SiteId is { } siteId)
        {
            var site = await db.Sites.FirstOrDefaultAsync(s => s.Id == siteId && s.ClientId == client.Id, ct) ?? throw new PortalException("Site not found.", 404);
            siteName = site.Name;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var rate = new ContractRate
        {
            AgencyId = client.AgencyId, ClientId = client.Id, SiteId = request.SiteId,
            ShiftName = string.IsNullOrWhiteSpace(request.ShiftName) ? null : request.ShiftName.Trim(),
            Unit = request.Unit, Amount = request.Amount, HoursPerDay = request.HoursPerDay, DaysPerMonth = request.DaysPerMonth,
            EffectiveFrom = request.EffectiveFrom, CreatedAt = now, UpdatedAt = now,
        };
        db.ContractRates.Add(rate);
        activity.Record(client.AgencyId, client.Id, actor.UserId, "billing.rate-added", "rate", $"{rate.Unit} {rate.Amount} from {rate.EffectiveFrom:yyyy-MM-dd}");
        await db.SaveChangesAsync(ct);
        return Map(rate, siteName);
    }

    private static void Validate(BillingProfileDto r)
    {
        if (string.IsNullOrWhiteSpace(r.LegalName))
            throw new PortalException("The registered name is required.");
        if (r.PaymentTermsDays is < 0 or > 365)
            throw new PortalException("Payment terms must be 0-365 days.");
        if (r.VatRate is < 0 or > 0.5m || r.WithholdingRate is < 0 or > 0.5m)
            throw new PortalException("VAT and withholding must be between 0% and 50%.");
        if (r.OvertimeMultiplier is < 1 or > 5 || r.NightDiffPremium is < 0 or > 2 || r.HolidayPremium is < 0 or > 5)
            throw new PortalException("Check the overtime multiplier, night differential and holiday premium.");
        var emails = SplitEmails(r.BillingEmails);
        if (emails.Any(e => !e.Contains('@') || e.Length > 254))
            throw new PortalException("One of the billing emails is not a valid address.");
    }

    public static IReadOnlyList<string> SplitEmails(string? value) =>
        (value ?? string.Empty).Split([',', ';', '\n', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.ToLowerInvariant()).Distinct().ToList();

    private static BillingProfileDto Map(ClientBillingProfile p) => new(
        p.ClientId, p.LegalName, p.Address, p.Tin, p.BillingEmails, p.PaymentTermsDays, p.Cycle, p.DefaultSource, p.DefaultDelivery, p.ShowInPortalByDefault,
        p.ApprovedOnlySending, p.AttachDtrSummary, p.RequireClientSignOff, p.VatRate, p.WithholdingRate, p.OvertimeMultiplier, p.NightDiffPremium, p.HolidayPremium,
        p.PaymentInstructions);

    private static RateDto Map(ContractRate r, string? siteName) =>
        new(r.Id, r.SiteId, siteName, r.ShiftName, r.Unit, r.Amount, r.HoursPerDay, r.DaysPerMonth, r.EffectiveFrom, Math.Round(BillingCalculator.HourlyEquivalent(r), 4));
}
