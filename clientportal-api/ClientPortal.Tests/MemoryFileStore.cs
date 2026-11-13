using ClientPortal.Core.Abstractions;

namespace ClientPortal.Tests;

/// <summary>An <see cref="IFileStore"/> kept in memory, for tests that upload or erase files.</summary>
public sealed class MemoryFileStore : IFileStore
{
    public Dictionary<string, byte[]> Files { get; } = [];

    public async Task SaveAsync(string key, Stream content, string contentType, CancellationToken ct = default)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        Files[key] = buffer.ToArray();
    }

    public Task<Stream?> OpenAsync(string key, CancellationToken ct = default) =>
        Task.FromResult<Stream?>(Files.TryGetValue(key, out var bytes) ? new MemoryStream(bytes) : null);

    public Task<int> DeleteFolderAsync(string folder, CancellationToken ct = default)
    {
        var keys = Files.Keys.Where(k => k.StartsWith(folder.TrimEnd('/') + "/", StringComparison.Ordinal)).ToList();
        foreach (var key in keys) Files.Remove(key);
        return Task.FromResult(keys.Count);
    }
}
