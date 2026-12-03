using System.Runtime.CompilerServices;

namespace Sunmeat.Portal;

public sealed class MemoryStorage(long capacityBytes = 64 * 1024 * 1024) : IPortalStorage
{
    private readonly object gate = new();
    private readonly Dictionary<StoragePath, (byte[]? Data, DateTimeOffset Modified)> entries = new()
    {
        [default] = (null, DateTimeOffset.UtcNow),
    };
    private readonly long capacity = capacityBytes is > 0 and <= int.MaxValue
        ? capacityBytes : throw new ArgumentOutOfRangeException(nameof(capacityBytes));
    private long used;
    private bool disposed;

    public string Name => "memory";
    public StorageCapabilities Capabilities => StorageCapabilities.Read | StorageCapabilities.Write |
        StorageCapabilities.List | StorageCapabilities.Directories | StorageCapabilities.AtomicReplacement |
        StorageCapabilities.SeekableRead;

    public ValueTask<Stream> OpenReadAsync(StoragePath path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            CheckDisposed();
            if (!entries.TryGetValue(path, out var entry) || entry.Data is null)
                throw new FileNotFoundException("File does not exist.", path.Value);
            return ValueTask.FromResult<Stream>(new MemoryStream(entry.Data, writable: false));
        }
    }

    public async ValueTask WriteAsync(StoragePath path, Stream content, StorageWriteOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        StorageRules.FilePath(path);
        using var result = new MemoryStream();
        await PortalStreams.CopyAsync(content, result, Math.Min(capacity, StorageRules.Limit(options?.MaxBytes)),
            cancellationToken, options?.Progress).ConfigureAwait(false);
        lock (gate)
        {
            CheckDisposed();
            cancellationToken.ThrowIfCancellationRequested();
            var current = entries.TryGetValue(path, out var entry);
            if (current && (entry.Data is null || options?.Overwrite != true))
                throw new IOException("Destination already exists.");
            var total = used - (entry.Data?.LongLength ?? 0) + result.Length;
            if (total > capacity) throw new IOException("Memory storage capacity exceeded.");
            AddDirectories(path.Parent);
            entries[path] = (result.ToArray(), DateTimeOffset.UtcNow);
            used = total;
        }
    }

    public ValueTask<StorageEntry?> GetInfoAsync(StoragePath path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            CheckDisposed();
            return ValueTask.FromResult(entries.TryGetValue(path, out var item) ? ToEntry(path, item) : null);
        }
    }

    public async IAsyncEnumerable<StorageEntry> ListAsync(StoragePath path, StorageListOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var info = await GetInfoAsync(path, cancellationToken).ConfigureAwait(false);
        if (info?.IsDirectory != true) throw new DirectoryNotFoundException(path.Value);
        StorageEntry[] snapshot;
        var prefix = path.IsRoot ? "" : path.Value + "/";
        lock (gate)
        {
            CheckDisposed();
            snapshot = entries.Where(item => !item.Key.IsRoot && item.Key != path &&
                (options?.Recursive == true ? item.Key.Value.StartsWith(prefix, StringComparison.Ordinal)
                                            : item.Key.Parent == path))
                .Select(item => ToEntry(item.Key, item.Value)).ToArray();
        }
        foreach (var entry in snapshot)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return entry;
        }
    }

    public ValueTask CreateDirectoryAsync(StoragePath path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            CheckDisposed();
            AddDirectories(path);
            return ValueTask.CompletedTask;
        }
    }

    public ValueTask DeleteAsync(StoragePath path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StorageRules.FilePath(path);
        lock (gate)
        {
            CheckDisposed();
            if (!entries.TryGetValue(path, out var entry)) return ValueTask.CompletedTask;
            if (entry.Data is null && entries.Keys.Any(key => key != path && key.Parent == path))
                throw new IOException("Directory is not empty.");
            entries.Remove(path);
            used -= entry.Data?.LongLength ?? 0;
            return ValueTask.CompletedTask;
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (gate)
        {
            entries.Clear();
            disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private void AddDirectories(StoragePath path)
    {
        var missing = new Stack<StoragePath>();
        var directory = path;
        while (!entries.TryGetValue(directory, out var entry))
        {
            missing.Push(directory);
            directory = directory.Parent;
        }
        if (entries[directory].Data is not null) throw new IOException("A parent path is a file.");
        while (missing.TryPop(out var item)) entries.Add(item, (null, DateTimeOffset.UtcNow));
    }

    private void CheckDisposed() => ObjectDisposedException.ThrowIf(disposed, this);

    private static StorageEntry ToEntry(StoragePath path, (byte[]? Data, DateTimeOffset Modified) item) =>
        new(path, item.Data is null, item.Data?.LongLength ?? 0, item.Modified);
}
