using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;

namespace ClientPortal.Api.Controllers;

public static class FormFileExtensions
{
    /// <summary>Reads an uploaded file into memory, refusing anything over the cap before it is fully read.</summary>
    public static async Task<UploadedFile> ToUploadAsync(this IFormFile? file, long maxBytes, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            throw new PortalException("Attach a file.");
        if (file.Length > maxBytes)
            throw new PortalException($"The file is larger than {maxBytes / (1024 * 1024)} MB.", 413);
        await using var stream = file.OpenReadStream();
        using var buffer = new MemoryStream((int)file.Length);
        await stream.CopyToAsync(buffer, ct);
        return new UploadedFile(file.FileName, file.ContentType, buffer.ToArray());
    }
}
