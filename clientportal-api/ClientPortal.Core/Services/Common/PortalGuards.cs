using ClientPortal.Core.Abstractions;

namespace ClientPortal.Core.Services.Common;

public static class AgencyGuard
{
    /// <summary>Agency staff must hold the named agency permission. Client users never pass.</summary>
    public static void RequireAgency(Actor actor, string permission)
    {
        if (!actor.AgencyCan(permission))
            throw new PortalException($"Missing permission '{permission}'.", 403);
    }
}

public static class EmailList
{
    /// <summary>A comma, semicolon, space or line separated list of addresses, lower-cased, without repeats.</summary>
    public static IReadOnlyList<string> Split(string? value) =>
        (value ?? string.Empty).Split([',', ';', '\n', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.ToLowerInvariant()).Distinct().ToList();
}

/// <summary>
/// Accepts only PDF, PNG and JPEG, judged by the file's first bytes rather than its name or the type the browser claims, and caps
/// the size. The stored key is made from a fresh id, never from the uploaded name, so a name can never steer where a file is written.
/// </summary>
public static class FileGuard
{
    public sealed record Checked(string ContentType, string Extension);

    public static Checked Validate(byte[] content, long maxBytes)
    {
        if (content.Length == 0)
            throw new PortalException("The file is empty.");
        if (content.Length > maxBytes)
            throw new PortalException($"The file is larger than {maxBytes / (1024 * 1024)} MB.", 413);

        if (content.Length >= 5 && content[0] == 0x25 && content[1] == 0x50 && content[2] == 0x44 && content[3] == 0x46 && content[4] == 0x2D)
            return new Checked("application/pdf", ".pdf");
        if (content.Length >= 8 && content[0] == 0x89 && content[1] == 0x50 && content[2] == 0x4E && content[3] == 0x47)
            return new Checked("image/png", ".png");
        if (content.Length >= 3 && content[0] == 0xFF && content[1] == 0xD8 && content[2] == 0xFF)
            return new Checked("image/jpeg", ".jpg");
        throw new PortalException("Only PDF, PNG or JPEG files can be uploaded.", 415);
    }

    public static string NewKey(Guid agencyId, Guid clientId, string category, string extension) =>
        $"{agencyId:N}/{clientId:N}/{category}/{Guid.NewGuid():N}{extension}";

    /// <summary>A display name safe to put in a download header: no path, no control characters.</summary>
    public static string DisplayName(string? fileName, string fallback)
    {
        var name = Path.GetFileName((fileName ?? string.Empty).Replace('\\', '/'));
        name = new string(name.Where(c => !char.IsControl(c) && c != '"').ToArray()).Trim();
        return name.Length == 0 ? fallback : name.Length > 200 ? name[..200] : name;
    }
}

/// <summary>Today as the agency lives it (Philippine time, UTC+8).</summary>
public static class LocalClock
{
    private static readonly TimeSpan Offset = TimeSpan.FromHours(8);

    public static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime + Offset);
}
