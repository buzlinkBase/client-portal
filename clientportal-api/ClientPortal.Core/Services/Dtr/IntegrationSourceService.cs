using System.Security.Cryptography;
using System.Text;
using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services.Dtr;

public interface IIntegrationSourceService
{
    Task<IReadOnlyList<SourceDto>> ListAsync(Actor actor, CancellationToken ct = default);
    Task<SourceKeyDto> CreateAsync(Actor actor, CreateSourceRequest request, CancellationToken ct = default);
    Task<SourceKeyDto> RotateAsync(Actor actor, Guid id, CancellationToken ct = default);
    Task<SourceDto> SetActiveAsync(Actor actor, Guid id, bool active, CancellationToken ct = default);

    /// <summary>Resolves an API key to the integration it belongs to; null for an unknown, wrong or disabled key.</summary>
    Task<IngestContext?> AuthenticateAsync(string? apiKey, CancellationToken ct = default);
}

/// <summary>
/// Keys look like <c>cpk_{prefix}.{secret}</c>. The prefix finds the source; only a SHA-256 of the secret is stored,
/// so a database leak does not leak working keys. The full key is shown once, on creation or rotation.
/// </summary>
public sealed class IntegrationSourceService(IPortalDb db, TimeProvider clock) : IIntegrationSourceService
{
    private static readonly TimeSpan TouchEvery = TimeSpan.FromMinutes(5);

    public async Task<IReadOnlyList<SourceDto>> ListAsync(Actor actor, CancellationToken ct = default)
    {
        RequireAgency(actor);
        return await db.IntegrationSources.Where(s => s.AgencyId == actor.AgencyId).OrderBy(s => s.Name)
            .Select(s => new SourceDto(s.Id, s.Name, s.KeyPrefix, s.IsActive, s.LastUsedAt)).ToListAsync(ct);
    }

    public async Task<SourceKeyDto> CreateAsync(Actor actor, CreateSourceRequest request, CancellationToken ct = default)
    {
        RequireAgency(actor);
        var name = (request.Name ?? string.Empty).Trim();
        if (name.Length is < 2 or > 100)
            throw new PortalException("Name must be 2-100 characters.");
        if (await db.IntegrationSources.AnyAsync(s => s.AgencyId == actor.AgencyId && s.Name == name, ct))
            throw new PortalException("An integration with this name already exists.", 409);

        var now = clock.GetUtcNow().UtcDateTime;
        var source = new IntegrationSource { AgencyId = actor.AgencyId, Name = name, CreatedAt = now, UpdatedAt = now };
        var key = NewKey(source);
        db.IntegrationSources.Add(source);
        await db.SaveChangesAsync(ct);
        return new SourceKeyDto(Map(source), key);
    }

    public async Task<SourceKeyDto> RotateAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        RequireAgency(actor);
        var source = await LoadAsync(actor, id, ct);
        var key = NewKey(source);
        source.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        return new SourceKeyDto(Map(source), key);
    }

    public async Task<SourceDto> SetActiveAsync(Actor actor, Guid id, bool active, CancellationToken ct = default)
    {
        RequireAgency(actor);
        var source = await LoadAsync(actor, id, ct);
        source.IsActive = active;
        source.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        return Map(source);
    }

    public async Task<IngestContext?> AuthenticateAsync(string? apiKey, CancellationToken ct = default)
    {
        if (!TryParse(apiKey, out var prefix, out var secret))
            return null;
        var source = await db.IntegrationSources.FirstOrDefaultAsync(s => s.KeyPrefix == prefix, ct);
        if (source is null || !source.IsActive)
            return null;
        var expected = Convert.FromHexString(source.KeyHash);
        if (!CryptographicOperations.FixedTimeEquals(Hash(secret), expected))
            return null;

        var now = clock.GetUtcNow().UtcDateTime;
        if (source.LastUsedAt is null || now - source.LastUsedAt > TouchEvery)
        {
            source.LastUsedAt = now;
            await db.SaveChangesAsync(ct);
        }
        return new IngestContext(source.AgencyId, source.Id, source.Name);
    }

    private static string NewKey(IntegrationSource source)
    {
        var prefix = Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        source.KeyPrefix = prefix;
        source.KeyHash = Convert.ToHexString(Hash(secret)).ToLowerInvariant();
        return $"cpk_{prefix}.{secret}";
    }

    private static byte[] Hash(string secret) => SHA256.HashData(Encoding.UTF8.GetBytes(secret));

    private static bool TryParse(string? key, out string prefix, out string secret)
    {
        prefix = secret = string.Empty;
        if (string.IsNullOrEmpty(key) || !key.StartsWith("cpk_", StringComparison.Ordinal))
            return false;
        var dot = key.IndexOf('.');
        if (dot < 5 || dot == key.Length - 1)
            return false;
        prefix = key[4..dot];
        secret = key[(dot + 1)..];
        return true;
    }

    private async Task<IntegrationSource> LoadAsync(Actor actor, Guid id, CancellationToken ct) =>
        await db.IntegrationSources.FirstOrDefaultAsync(s => s.Id == id && s.AgencyId == actor.AgencyId, ct)
        ?? throw new PortalException("Integration not found.", 404);

    private static SourceDto Map(IntegrationSource s) => new(s.Id, s.Name, s.KeyPrefix, s.IsActive, s.LastUsedAt);

    private static void RequireAgency(Actor actor)
    {
        if (!actor.IsAgency)
            throw new PortalException("Agency access required.", 403);
    }
}
