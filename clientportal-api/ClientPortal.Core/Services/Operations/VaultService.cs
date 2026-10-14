using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Core.Services.Billing;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClientPortal.Core.Services.Operations;

public interface IVaultService
{
    Task<IReadOnlyList<GuardVaultRow>> GuardsAsync(Actor actor, Guid? clientId, CancellationToken ct = default);
    Task<IReadOnlyList<GuardDocumentDto>> ListAsync(Actor actor, Guid? clientId, Guid? guardId, CancellationToken ct = default);
    Task<IReadOnlyList<GuardDocumentDto>> ExpiringAsync(Actor actor, Guid? clientId, int withinDays, CancellationToken ct = default);
    Task<GuardDocumentDto> UploadAsync(Actor actor, UploadGuardDocumentRequest request, UploadedFile file, CancellationToken ct = default);
    Task DeleteAsync(Actor actor, Guid id, CancellationToken ct = default);
    Task<(Stream Content, string FileName, string ContentType)> OpenFileAsync(Actor actor, Guid id, CancellationToken ct = default);
}

/// <summary>
/// Licenses, clearances, medical certificates and safety credentials of deployed guards. The agency keeps them; a client sees and downloads only
/// the documents of guards who work at its sites. A document past its expiry date is flagged, and the agency has a list of those about to expire.
/// </summary>
public sealed class VaultService(IPortalDb db, IFileStore files, IActivityRecorder activity, IOptions<PortalSettings> options, TimeProvider clock) : IVaultService
{
    public const int SoonDays = 60;

    public async Task<IReadOnlyList<GuardVaultRow>> GuardsAsync(Actor actor, Guid? clientId, CancellationToken ct = default)
    {
        var (guardsQuery, _) = await ScopeAsync(actor, clientId, ct);
        var guards = await guardsQuery.OrderBy(g => g.FullName).ToListAsync(ct);
        var ids = guards.Select(g => g.Id).ToList();
        var documents = await db.GuardDocuments.Where(d => ids.Contains(d.GuardId)).ToListAsync(ct);
        var today = Today();

        return guards.Select(g =>
        {
            var mine = documents.Where(d => d.GuardId == g.Id).ToList();
            var dated = mine.Where(d => d.ExpiresOn is not null).Select(d => d.ExpiresOn!.Value).ToList();
            return new GuardVaultRow(g.Id, g.Code, g.FullName, g.ClientId, mine.Count, dated.Count == 0 ? null : dated.Min(),
                mine.Count(d => d.ExpiresOn is { } e && e < today), mine.Count(d => d.ExpiresOn is { } e && e >= today && e <= today.AddDays(SoonDays)));
        }).ToList();
    }

    public async Task<IReadOnlyList<GuardDocumentDto>> ListAsync(Actor actor, Guid? clientId, Guid? guardId, CancellationToken ct = default)
    {
        var (guardsQuery, _) = await ScopeAsync(actor, clientId, ct);
        var q = db.GuardDocuments.Where(d => guardsQuery.Select(g => g.Id).Contains(d.GuardId));
        if (guardId is { } g) q = q.Where(d => d.GuardId == g);
        return await MapAsync(await q.OrderBy(d => d.ExpiresOn == null).ThenBy(d => d.ExpiresOn).Take(500).ToListAsync(ct), ct);
    }

    public async Task<IReadOnlyList<GuardDocumentDto>> ExpiringAsync(Actor actor, Guid? clientId, int withinDays, CancellationToken ct = default)
    {
        if (!actor.IsAgency)
            throw new PortalException("Forbidden.", 403);
        BillingGuard.RequireAgency(actor, AgencyPermissions.OperationsView);
        var limit = Today().AddDays(Math.Clamp(withinDays, 1, 365));
        var q = db.GuardDocuments.Where(d => d.AgencyId == actor.AgencyId && d.ExpiresOn != null && d.ExpiresOn <= limit);
        if (clientId is { } c) q = q.Where(d => d.ClientId == c);
        return await MapAsync(await q.OrderBy(d => d.ExpiresOn).Take(500).ToListAsync(ct), ct);
    }

    public async Task<GuardDocumentDto> UploadAsync(Actor actor, UploadGuardDocumentRequest request, UploadedFile file, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.OperationsManage);
        var guard = await db.Guards.FirstOrDefaultAsync(g => g.Id == request.GuardId && g.AgencyId == actor.AgencyId, ct) ?? throw new PortalException("Guard not found.", 404);
        var title = (request.Title ?? string.Empty).Trim();
        if (title.Length is 0 or > 200)
            throw new PortalException("Give the document a title of up to 200 characters.");
        if (request.IssuedOn is { } issued && request.ExpiresOn is { } expires && expires < issued)
            throw new PortalException("The expiry date is before the issue date.");

        var checkedFile = FileGuard.Validate(file.Content, options.Value.MaxUploadBytes);
        var key = FileGuard.NewKey(guard.AgencyId, guard.ClientId, "vault", checkedFile.Extension);
        await files.SaveAsync(key, new MemoryStream(file.Content), checkedFile.ContentType, ct);

        var now = clock.GetUtcNow().UtcDateTime;
        var document = new GuardDocument
        {
            AgencyId = guard.AgencyId, ClientId = guard.ClientId, GuardId = guard.Id, Kind = request.Kind, Title = title, Number = request.Number?.Trim(), IssuedOn = request.IssuedOn,
            ExpiresOn = request.ExpiresOn, FileKey = key, FileName = FileGuard.DisplayName(file.FileName, "document" + checkedFile.Extension), FileContentType = checkedFile.ContentType,
            UploadedBy = actor.Name, CreatedAt = now, UpdatedAt = now,
        };
        db.GuardDocuments.Add(document);
        activity.Record(guard.AgencyId, guard.ClientId, actor.UserId, "vault.uploaded", "guard-document", $"{guard.FullName}: {title}", actorName: actor.Name);
        await db.SaveChangesAsync(ct);
        return (await MapAsync([document], ct))[0];
    }

    public async Task DeleteAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        BillingGuard.RequireAgency(actor, AgencyPermissions.OperationsManage);
        var document = await db.GuardDocuments.FirstOrDefaultAsync(d => d.Id == id && d.AgencyId == actor.AgencyId, ct) ?? throw new PortalException("Document not found.", 404);
        db.GuardDocuments.Remove(document);
        activity.Record(document.AgencyId, document.ClientId, actor.UserId, "vault.deleted", "guard-document", document.Title, actorName: actor.Name);
        await db.SaveChangesAsync(ct);
    }

    public async Task<(Stream Content, string FileName, string ContentType)> OpenFileAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        var document = await db.GuardDocuments.FirstOrDefaultAsync(d => d.Id == id && d.AgencyId == actor.AgencyId, ct) ?? throw new PortalException("Document not found.", 404);
        var (guardsQuery, _) = await ScopeAsync(actor, actor.IsAgency ? document.ClientId : null, ct);
        if (!await guardsQuery.AnyAsync(g => g.Id == document.GuardId, ct))
            throw new PortalException("Document not found.", 404);
        var stream = await files.OpenAsync(document.FileKey, ct) ?? throw new PortalException("The file is no longer available.", 404);
        return (stream, document.FileName, document.FileContentType);
    }

    // ---- helpers -------------------------------------------------------------------------------------------------

    private DateOnly Today() => LocalClock.Today(clock);

    /// <summary>The guards the caller may see: any client's for the agency, the visible ones for a client user.</summary>
    private async Task<(IQueryable<Guard> Guards, Guid ClientId)> ScopeAsync(Actor actor, Guid? clientId, CancellationToken ct)
    {
        if (actor.IsAgency)
        {
            BillingGuard.RequireAgency(actor, AgencyPermissions.OperationsView);
            var q = db.Guards.Where(g => g.AgencyId == actor.AgencyId);
            if (clientId is { } c) q = q.Where(g => g.ClientId == c);
            return (q, clientId ?? Guid.Empty);
        }

        await OpsAccess.RequireClientAsync(db, actor, Permissions.VaultView, PortalModule.DocumentVault, ct);
        var visible = (await OpsAccess.GuardIdsAsync(db, actor, Today(), ct)).ToList();
        return (db.Guards.Where(g => g.ClientId == actor.ClientId && visible.Contains(g.Id)), actor.ClientId!.Value);
    }

    private async Task<IReadOnlyList<GuardDocumentDto>> MapAsync(IReadOnlyList<GuardDocument> documents, CancellationToken ct)
    {
        var ids = documents.Select(d => d.GuardId).Distinct().ToList();
        var names = await db.Guards.Where(g => ids.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.FullName, ct);
        var today = Today();
        return documents.Select(d =>
        {
            int? days = d.ExpiresOn is { } e ? e.DayNumber - today.DayNumber : null;
            var status = days is null ? "NoExpiry" : days < 0 ? "Expired" : days <= SoonDays ? "ExpiringSoon" : "Valid";
            return new GuardDocumentDto(d.Id, d.GuardId, names.GetValueOrDefault(d.GuardId, "—"), d.ClientId, d.Kind, d.Title, d.Number, d.IssuedOn, d.ExpiresOn, status, days, d.FileName, d.UploadedBy);
        }).ToList();
    }
}
