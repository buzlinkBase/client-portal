using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services.Operations;

public sealed record BrandingLogo(byte[] Content, string ContentType, int Version);

public interface IBrandingService
{
    /// <summary>Saves the agency's name and logo as HRIS sent them (one row; the last one wins). A bad row is reported, not saved.</summary>
    Task<IngestResult> UpsertAsync(IngestContext ctx, IReadOnlyList<BrandingIngest> rows, CancellationToken ct = default);

    /// <summary>The agency's name and logo flag, or null when HRIS never sent any (the portal then shows its own).</summary>
    Task<BrandingDto?> GetAsync(Guid agencyId, CancellationToken ct = default);

    Task<BrandingLogo?> GetLogoAsync(Guid agencyId, CancellationToken ct = default);
}

/// <summary>
/// The agency's brand for its clients' eyes: name and logo. HRIS owns them; this only keeps the last copy it was sent. The logo is checked
/// by its bytes, not its claimed type, and only plain raster images are kept, so what the portal later serves can never run script.
/// </summary>
public sealed class BrandingService(IPortalDb db, TimeProvider clock) : IBrandingService
{
    public const int MaxNameLength = 200;
    public const int MaxLogoBytes = 2 * 1024 * 1024;
    private const string Key = "branding";

    public async Task<IngestResult> UpsertAsync(IngestContext ctx, IReadOnlyList<BrandingIngest> rows, CancellationToken ct = default)
    {
        // One brand per agency: if a batch holds several, the last one is what the agency looks like now.
        var row = rows.Count == 0 ? null : rows[^1];
        if (row is null)
            return new IngestResult(0, 0, []);

        var name = (row.Name ?? string.Empty).Trim();
        if (name.Length == 0 || name.Length > MaxNameLength)
            return Rejected($"The name must be 1 to {MaxNameLength} characters.");

        byte[]? logo = null;
        string? contentType = null;
        if (!string.IsNullOrWhiteSpace(row.LogoBase64))
        {
            try
            {
                logo = Convert.FromBase64String(row.LogoBase64);
            }
            catch (FormatException)
            {
                return Rejected("The logo is not valid base64.");
            }
            if (logo.Length == 0 || logo.Length > MaxLogoBytes)
                return Rejected($"The logo must be up to {MaxLogoBytes / (1024 * 1024)} MB.");
            contentType = ImageType.Detect(logo);
            if (contentType is null)
                return Rejected("The logo must be a PNG, JPEG or WebP image.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var existing = await db.AgencyBrandings.FirstOrDefaultAsync(b => b.AgencyId == ctx.AgencyId, ct);
        if (existing is null)
        {
            db.AgencyBrandings.Add(new AgencyBranding
            {
                AgencyId = ctx.AgencyId, Name = name, Logo = logo, LogoContentType = contentType, Version = 1, CreatedAt = now, UpdatedAt = now,
            });
        }
        else if (existing.Name != name || existing.LogoContentType != contentType || !SameBytes(existing.Logo, logo))
        {
            existing.Name = name;
            existing.Logo = logo;
            existing.LogoContentType = contentType;
            existing.Version++;
            existing.UpdatedAt = now;
        }
        await db.SaveChangesAsync(ct);
        return new IngestResult(1, 0, []);
    }

    public async Task<BrandingDto?> GetAsync(Guid agencyId, CancellationToken ct = default)
    {
        var row = await db.AgencyBrandings.AsNoTracking().Where(b => b.AgencyId == agencyId)
            .Select(b => new { b.Name, HasLogo = b.Logo != null, b.Version }).FirstOrDefaultAsync(ct);
        return row is null ? null : new BrandingDto(agencyId, row.Name, row.HasLogo, row.Version);
    }

    public async Task<BrandingLogo?> GetLogoAsync(Guid agencyId, CancellationToken ct = default)
    {
        var row = await db.AgencyBrandings.AsNoTracking().FirstOrDefaultAsync(b => b.AgencyId == agencyId && b.Logo != null, ct);
        return row?.Logo is null || row.LogoContentType is null ? null : new BrandingLogo(row.Logo, row.LogoContentType, row.Version);
    }

    private static IngestResult Rejected(string error) => new(0, 1, [new IngestRowError(Key, error)]);

    private static bool SameBytes(byte[]? a, byte[]? b) => a is null || b is null ? a is null && b is null : a.AsSpan().SequenceEqual(b);
}

/// <summary>Recognises the few image types the portal will keep, from their first bytes.</summary>
public static class ImageType
{
    public static string? Detect(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 8 && bytes[..8].SequenceEqual((byte[])[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
            return "image/png";
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
            return "image/jpeg";
        if (bytes.Length >= 12 && bytes[..4].SequenceEqual("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8))
            return "image/webp";
        return null;
    }
}
