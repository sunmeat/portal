using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace Sunmeat.Portal;

/// <summary>File storage rooted in a directory controlled by the application.</summary>
public sealed class LocalStorage : IPortalStorage, INativeMoveStorage
{
    private readonly string root;
    private readonly bool temporary;
    private bool disposed;

    public LocalStorage(string directory) : this(directory, false) { }

    internal LocalStorage(string directory, bool temporary)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        this.temporary = temporary;
        Directory.CreateDirectory(root);
        CheckLink(root);
    }

    public string Name => temporary ? "temporary" : "local";
    public StorageCapabilities Capabilities => StorageCapabilities.Read | StorageCapabilities.Write |
        StorageCapabilities.List | StorageCapabilities.Directories | StorageCapabilities.AtomicReplacement |
        StorageCapabilities.SeekableRead | StorageCapabilities.NativeMove |
        (OperatingSystem.IsBrowser() ? StorageCapabilities.None : StorageCapabilities.Watch);
    public StringComparer PathComparer => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public ValueTask<Stream> OpenReadAsync(StoragePath path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StorageRules.FilePath(path);
        return ValueTask.FromResult<Stream>(new FileStream(Resolve(path), FileMode.Open, FileAccess.Read,
            FileShare.Read | FileShare.Delete, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan));
    }

    public async ValueTask WriteAsync(StoragePath path, Stream content, StorageWriteOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        cancellationToken.ThrowIfCancellationRequested();
        StorageRules.FilePath(path);
        var limit = StorageRules.Limit(options?.MaxBytes);
        var destination = Resolve(path);
        Directory.CreateDirectory(Resolve(path.Parent));
        var staging = Path.Combine(Path.GetDirectoryName(destination)!, StoragePath.StagePrefix + Guid.NewGuid().ToString("N"));
        var committed = false;
        try
        {
            await using (var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await PortalStreams.CopyAsync(content, output, limit, cancellationToken, options?.Progress).ConfigureAwait(false);
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(staging, Resolve(path), options?.Overwrite == true);
            committed = true;
        }
        finally
        {
            if (!committed) File.Delete(staging);
        }
    }

    public ValueTask<StorageEntry?> GetInfoAsync(StoragePath path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var full = Resolve(path);
        var attributes = Attributes(full);
        if (attributes is null) return ValueTask.FromResult<StorageEntry?>(null);
        var directory = attributes.Value.HasFlag(FileAttributes.Directory);
        return ValueTask.FromResult<StorageEntry?>(new(path, directory,
            directory ? 0 : new FileInfo(full).Length, File.GetLastWriteTimeUtc(full)));
    }

    public async IAsyncEnumerable<StorageEntry> ListAsync(StoragePath path, StorageListOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var pending = new Stack<StoragePath>();
        pending.Push(path);
        while (pending.TryPop(out var directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var file in Directory.EnumerateFileSystemEntries(Resolve(directory)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Attributes(file) is not { } attributes || attributes.HasFlag(FileAttributes.ReparsePoint))
                    continue;
                StoragePath name;
                try { name = new(Path.GetFileName(file)); }
                catch (ArgumentException) { continue; }
                var child = directory.Combine(name);
                var info = await GetInfoAsync(child, cancellationToken).ConfigureAwait(false);
                if (info is null) continue;
                yield return info;
                if (info.IsDirectory && options?.Recursive == true) pending.Push(child);
            }
        }
    }

    public ValueTask CreateDirectoryAsync(StoragePath path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Resolve(path));
        return ValueTask.CompletedTask;
    }

    public ValueTask DeleteAsync(StoragePath path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StorageRules.FilePath(path);
        var full = Resolve(path);
        if (Directory.Exists(full)) Directory.Delete(full, recursive: false);
        else File.Delete(full);
        return ValueTask.CompletedTask;
    }

    public ValueTask MoveFileAsync(StoragePath source, StoragePath destination, bool overwrite = false,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StorageRules.FilePath(source);
        StorageRules.FilePath(destination);
        var from = Resolve(source);
        var to = Resolve(destination);
        if (PathComparer.Equals(from, to)) throw new IOException("Source and destination are the same.");
        Directory.CreateDirectory(Resolve(destination.Parent));
        File.Move(from, to, overwrite);
        return ValueTask.CompletedTask;
    }

    public async IAsyncEnumerable<StorageChange> WatchAsync(StoragePath directory = default, bool recursive = false,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var watcher = new FileSystemWatcher(Resolve(directory)) { IncludeSubdirectories = recursive };
        var events = Channel.CreateBounded<StorageChange>(256);
        watcher.Created += (_, change) => Report(change);
        watcher.Changed += (_, change) => Report(change);
        watcher.Deleted += (_, change) => Report(change);
        watcher.Renamed += (_, change) => Report(change);
        watcher.Error += (_, error) => events.Writer.TryComplete(error.GetException());
        watcher.EnableRaisingEvents = true;
        await foreach (var change in events.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            yield return change;

        void Report(FileSystemEventArgs change)
        {
            var current = GetPath(change.Name);
            var previous = change is RenamedEventArgs rename ? GetPath(rename.OldName) : null;
            if (current is null && previous is null) return;
            var kind = current is null ? WatcherChangeTypes.Deleted :
                change is RenamedEventArgs && previous is null ? WatcherChangeTypes.Created : change.ChangeType;
            var item = new StorageChange(current ?? previous.GetValueOrDefault(), kind, previous);
            if (!events.Writer.TryWrite(item))
                events.Writer.TryComplete(new IOException("File watch buffer overflow. List the directory again."));
        }

        StoragePath? GetPath(string? name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            try { return directory.Combine(name.Replace(Path.DirectorySeparatorChar, '/')); }
            catch (ArgumentException) { return null; }
        }
    }

    public ValueTask DisposeAsync()
    {
        if (!disposed && temporary && Directory.Exists(root))
        {
            CheckLink(root);
            Directory.Delete(root, recursive: true);
        }
        disposed = true;
        return ValueTask.CompletedTask;
    }

    internal bool IsSameFile(StoragePath path, LocalStorage other, StoragePath otherPath) =>
        PathComparer.Equals(Resolve(path), other.Resolve(otherPath));

    internal bool Overlaps(LocalStorage other) => Contains(root, other.root) || Contains(other.root, root);

    private bool Contains(string parent, string child)
    {
        if (PathComparer.Equals(parent, child)) return true;
        var prefix = Path.EndsInDirectorySeparator(parent) ? parent : parent + Path.DirectorySeparatorChar;
        return child.Length >= prefix.Length && PathComparer.Equals(child[..prefix.Length], prefix);
    }

    private string Resolve(StoragePath path)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var full = root;
        CheckLink(full);
        if (path.IsRoot) return full;
        foreach (var part in path.Value.Split('/'))
        {
            full = Path.Combine(full, part);
            CheckLink(full);
        }
        return full;
    }

    private static void CheckLink(string path)
    {
        if (Attributes(path)?.HasFlag(FileAttributes.ReparsePoint) == true)
            throw new IOException("Symbolic links and reparse points are not permitted.");
    }

    private static FileAttributes? Attributes(string path)
    {
        try { return File.GetAttributes(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }
}

public sealed record StorageChange(StoragePath Path, WatcherChangeTypes Kind, StoragePath? PreviousPath);
