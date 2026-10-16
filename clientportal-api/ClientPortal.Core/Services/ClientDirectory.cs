using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services;

/// <summary>What HRIS told the portal about one of its clients.</summary>
public sealed record HrisClientChange(Guid AgencyId, Guid ClientId, string Code, string Name, string Status, bool Deleted);

public interface IClientDirectory
{
    /// <summary>
    /// Finds the portal's copy of an HRIS client, or creates it with the same id. <paramref name="activate"/> switches a client that is off
    /// on (inviting its first admin is the agency deciding to give the client access).
    /// </summary>
    Task<Client> EnsureAsync(Guid agencyId, HrisClientRef hris, bool activate, CancellationToken ct = default);

    /// <summary>
    /// Applies a change made to a client in HRIS: a new client appears (switched off), a rename follows, and a client that is made inactive or
    /// deleted in HRIS is switched off, which takes every user under it off with it. A client HRIS switched off comes back when HRIS
    /// reactivates it; one the agency suspended in the portal stays suspended.
    /// </summary>
    Task ApplyHrisChangeAsync(HrisClientChange change, CancellationToken ct = default);
}

/// <summary>
/// HRIS is where clients are kept; the portal holds a copy under the same id. This is the one place that creates or changes that copy, so
/// the invite, the message from HRIS and the agency's own switch all follow the same rules.
/// </summary>
public sealed class ClientDirectory(
    IPortalDb db, ITenantAccess tenant, ClientAccessCache cache, IActivityRecorder activity, TimeProvider clock, ILiveEvents? live = null) : IClientDirectory
{
    private const string ActiveStatus = "ACTIVE";

    // Open browsers of the client's people are told to ask again (they may have just lost access). Never fails the change that caused it.
    private async Task AnnounceAsync(Guid clientId, string reason, CancellationToken ct)
    {
        if (live is null)
            return;
        try
        {
            await live.ClientAccessChangedAsync(clientId, reason, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The next request from each browser is refused anyway; this only makes it sooner.
        }
    }

    public async Task<Client> EnsureAsync(Guid agencyId, HrisClientRef hris, bool activate, CancellationToken ct = default)
    {
        var code = (hris.Code ?? string.Empty).Trim().ToUpperInvariant();
        var name = (hris.Name ?? string.Empty).Trim();
        var client = await FindAsync(agencyId, hris.Id, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var becameActive = false;

        if (client is null)
        {
            if (code.Length == 0 || name.Length == 0)
                throw new PortalException("The client's code and name are required.");
            if (await db.Clients.AnyAsync(c => c.AgencyId == agencyId && c.Code == code, ct))
                throw new PortalException("A client with this code already exists.", 409);

            client = new Client
            {
                Id = hris.Id, AgencyId = agencyId, ExternalId = hris.Id.ToString("D"), Code = code, Name = name,
                IsActive = activate, CreatedAt = now, UpdatedAt = now,
            };
            db.Clients.Add(client);
            ClientProvisioner.Seed(db, client, null, now);
            activity.Record(agencyId, client.Id, null, "client.created", "client", $"{code} {name} (from HRIS)");
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // Someone else (another invite, or the message from HRIS) made this client a moment ago and the unique id or code refused ours.
                // Start from what is really stored; the client they made is the client, so this call carries on with it.
                db.ResetTracking();
                client = await FindAsync(agencyId, hris.Id, ct) ?? throw new PortalException("A client with this code already exists.", 409);
                if (activate && !client.IsActive)
                {
                    client.IsActive = true;
                    client.DeactivatedBy = null;
                    client.UpdatedAt = now;
                    becameActive = true;
                    await db.SaveChangesAsync(ct);
                }
            }
        }
        else
        {
            var changed = false;
            becameActive = activate && !client.IsActive;
            if (name.Length > 0 && client.Name != name)
            {
                client.Name = name;
                changed = true;
            }
            if (client.ExternalId is null)
            {
                client.ExternalId = hris.Id.ToString("D");
                changed = true;
            }
            if (activate && !client.IsActive)
            {
                client.IsActive = true;
                client.DeactivatedBy = null;
                activity.Record(agencyId, client.Id, null, "client.activated", "client", client.Code);
                changed = true;
            }
            if (changed)
            {
                client.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
            }
            else if (!activate)
                return client;

            // When activating, Tenant Service is told even if nothing changed here: an earlier attempt may have saved the client and then failed to reach it.
        }

        // The client must be known to Tenant Service before anyone can be given a role in it, so unlike ingestion a refusal here is the caller's problem.
        await tenant.UpsertClientAsync(client.AgencyId, client.Id, client.ExternalId, client.Name, client.IsActive, ct);
        cache.InvalidateClient(client.Id);
        if (becameActive)
            await AnnounceAsync(client.Id, "activated", ct);
        return client;
    }

    public async Task ApplyHrisChangeAsync(HrisClientChange change, CancellationToken ct = default)
    {
        var wantActive = !change.Deleted && string.Equals(change.Status?.Trim(), ActiveStatus, StringComparison.OrdinalIgnoreCase);
        var client = await FindAsync(change.AgencyId, change.ClientId, ct);

        if (client is null)
        {
            // Nothing to switch off, and a client that is gone or inactive in HRIS is not worth introducing. New clients arrive switched off:
            // the agency (or the first invite) turns them on.
            if (wantActive)
                await EnsureAsync(change.AgencyId, new HrisClientRef(change.ClientId, change.Code, change.Name), activate: false, ct);
            return;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var name = (change.Name ?? string.Empty).Trim();
        var renamed = name.Length > 0 && client.Name != name;
        var wasActive = client.IsActive;
        if (renamed)
            client.Name = name;
        client.ExternalId ??= change.ClientId.ToString("D");

        if (!wantActive && client.IsActive)
        {
            client.IsActive = false;
            client.DeactivatedBy = ClientDeactivation.Hris;
            activity.Record(client.AgencyId, client.Id, null, "client.deactivated", "client", $"{client.Code} (from HRIS)");
        }
        else if (wantActive && !client.IsActive && client.DeactivatedBy == ClientDeactivation.Hris)
        {
            client.IsActive = true;
            client.DeactivatedBy = null;
            activity.Record(client.AgencyId, client.Id, null, "client.activated", "client", $"{client.Code} (from HRIS)");
        }

        if (!renamed && client.IsActive == wasActive)
            return;

        client.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await tenant.UpsertClientAsync(client.AgencyId, client.Id, client.ExternalId, client.Name, client.IsActive, ct);
        cache.InvalidateClient(client.Id);
        if (client.IsActive != wasActive)
            await AnnounceAsync(client.Id, client.IsActive ? "activated" : "deactivated", ct);
    }

    private Task<Client?> FindAsync(Guid agencyId, Guid hrisId, CancellationToken ct)
    {
        var external = hrisId.ToString("D");
        return db.Clients.FirstOrDefaultAsync(c => c.AgencyId == agencyId && (c.Id == hrisId || c.ExternalId == external), ct);
    }
}
