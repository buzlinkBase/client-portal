using ClientPortal.Core.Abstractions;

namespace ClientPortal.Infrastructure;

/// <summary>
/// Files on local disk under one root folder. Used in development and on a single server; a cloud store replaces it behind
/// <see cref="IFileStore"/>. Every key is resolved against the root and refused if it would leave it.
/// </summary>
public sealed class LocalFileStore : IFileStore
{
    private readonly string _root;

    public LocalFileStore(string root)
    {
        _root = Path.GetFullPath(root);
        Directory.CreateDirectory(_root);
    }

    public async Task SaveAsync(string key, Stream content, string contentType, CancellationToken ct = default)
    {
        var path = Resolve(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await content.CopyToAsync(target, ct);
    }

    public Task<Stream?> OpenAsync(string key, CancellationToken ct = default)
    {
        var path = Resolve(key);
        Stream? stream = File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read) : null;
        return Task.FromResult(stream);
    }

    public Task<int> DeleteFolderAsync(string folder, CancellationToken ct = default)
    {
        var path = Resolve(folder);
        if (!Directory.Exists(path)) return Task.FromResult(0);
        var count = Directory.GetFiles(path, "*", SearchOption.AllDirectories).Length;
        Directory.Delete(path, recursive: true);
        return Task.FromResult(count);
    }

    private string Resolve(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Contains("..") || Path.IsPathRooted(key))
            throw new ArgumentException("Invalid file key.", nameof(key));
        var path = Path.GetFullPath(Path.Combine(_root, key.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException("Invalid file key.", nameof(key));
        return path;
    }
}
