using System.Runtime.CompilerServices;

namespace Sunmeat.Portal;

public static class StorageOperations
{
    public static async IAsyncEnumerable<StorageEntry> SearchAsync(this IPortalStorage storage,
        StoragePath directory, string suffix, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(suffix);
        await foreach (var entry in storage.ListAsync(directory, new(Recursive: true), cancellationToken).ConfigureAwait(false))
            if (!entry.IsDirectory && entry.Path.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                yield return entry;
    }

    public static async ValueTask<IReadOnlyList<IReadOnlyList<StoragePath>>> FindDuplicatesAsync(
        this IPortalStorage storage, StoragePath directory = default, int maxEntries = 10_000,
        CancellationToken cancellationToken = default)
    {
        var files = (await SnapshotAsync(storage, directory, maxEntries, cancellationToken).ConfigureAwait(false))
            .Where(entry => !entry.IsDirectory);
        var duplicates = new List<IReadOnlyList<StoragePath>>();
        foreach (var group in files.GroupBy(file => file.Length).Where(group => group.Count() > 1))
        {
            var hashes = new Dictionary<string, List<StoragePath>>(StringComparer.Ordinal);
            foreach (var file in group)
            {
                var hash = await storage.Sha256Async(file.Path, cancellationToken).ConfigureAwait(false);
                if (!hashes.TryGetValue(hash, out var matches)) hashes.Add(hash, matches = []);
                matches.Add(file.Path);
            }
            duplicates.AddRange(hashes.Values.Where(group => group.Count > 1).Select(group => group.AsReadOnly()));
        }
        return duplicates.AsReadOnly();
    }

    internal static async ValueTask<List<StorageEntry>> SnapshotAsync(IPortalStorage storage, StoragePath directory,
        int maxEntries, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEntries);
        var entries = new List<StorageEntry>();
        await foreach (var entry in storage.ListAsync(directory, new(Recursive: true), cancellationToken).ConfigureAwait(false))
        {
            if (entries.Count == maxEntries) throw new IOException("The configured entry limit was exceeded.");
            entries.Add(entry);
        }
        return entries;
    }
}

public sealed class MountTable
{
    private readonly Dictionary<string, IPortalStorage> mounts = new(StringComparer.Ordinal);

    public void Mount(string name, IPortalStorage storage)
    {
        ArgumentNullException.ThrowIfNull(storage);
        var path = new StoragePath(name);
        if (path.IsRoot || path.Name != path.Value)
            throw new ArgumentException("Expected a single mount name.", nameof(name));
        mounts.Add(name, storage);
    }

    public (IPortalStorage Storage, StoragePath Path) Resolve(StoragePath path)
    {
        var slash = path.Value.IndexOf('/');
        var name = slash < 0 ? path.Value : path.Value[..slash];
        if (!mounts.TryGetValue(name, out var storage)) throw new KeyNotFoundException("Unknown storage mount.");
        return (storage, slash < 0 ? default : new StoragePath(path.Value[(slash + 1)..]));
    }
}
