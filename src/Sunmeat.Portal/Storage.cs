namespace Sunmeat.Portal;

[Flags]
public enum StorageCapabilities
{
    None = 0,
    Read = 1,
    Write = 2,
    List = 4,
    Directories = 8,
    AtomicReplacement = 16,
    SeekableRead = 32,
    NativeMove = 64,
    Watch = 128,
}

public readonly record struct StoragePath
{
    internal const string StagePrefix = ".portal-stage-";
    private readonly string? value;
    public string Value => value ?? "";
    public bool IsRoot => Value.Length == 0;
    public string Name => Value[(Value.LastIndexOf('/') + 1)..];
    public StoragePath Parent => Value.LastIndexOf('/') is var index && index >= 0 ? new(Value[..index]) : default;

    public StoragePath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Length > 4096) throw new ArgumentException("Storage path is too long.", nameof(path));
        if (path.Length != 0)
        {
            foreach (var segment in path.Split('/'))
            {
                var stem = segment.Split('.')[0].TrimEnd(' ');
                if (segment.Length is 0 or > 255 || segment is "." or ".." ||
                    segment.EndsWith('.') || segment.EndsWith(' ') ||
                    segment.StartsWith(StagePrefix, StringComparison.OrdinalIgnoreCase) ||
                    segment.Any(c => char.IsControl(c) || "<>:\"\\|?*".Contains(c)) ||
                    ReservedNames.Contains(stem))
                    throw new ArgumentException("Expected a portable, relative storage path.", nameof(path));
            }
        }
        value = path.Length == 0 ? null : path;
    }

    private static readonly HashSet<string> ReservedNames = new(
        new[] { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$" }
            .Concat("123456789¹²³".SelectMany(n => new[] { $"COM{n}", $"LPT{n}" })),
        StringComparer.OrdinalIgnoreCase);

    public StoragePath Combine(StoragePath child) => IsRoot ? child : child.IsRoot ? this : new(Value + "/" + child.Value);
    public static implicit operator StoragePath(string path) => new(path);
    public override string ToString() => Value;
}

public sealed record StorageEntry(StoragePath Path, bool IsDirectory, long Length, DateTimeOffset ModifiedAt);
public sealed record StorageWriteOptions(bool Overwrite = false, long? MaxBytes = null, IProgress<long>? Progress = null);
public sealed record StorageListOptions(bool Recursive = false);

public interface IPortalStorage : IAsyncDisposable
{
    string Name { get; }
    StorageCapabilities Capabilities { get; }
    StringComparer PathComparer => StringComparer.Ordinal;
    ValueTask<Stream> OpenReadAsync(StoragePath path, CancellationToken cancellationToken = default);
    ValueTask WriteAsync(StoragePath path, Stream content, StorageWriteOptions? options = null,
        CancellationToken cancellationToken = default);
    ValueTask<StorageEntry?> GetInfoAsync(StoragePath path, CancellationToken cancellationToken = default);
    IAsyncEnumerable<StorageEntry> ListAsync(StoragePath path, StorageListOptions? options = null,
        CancellationToken cancellationToken = default);
    ValueTask CreateDirectoryAsync(StoragePath path, CancellationToken cancellationToken = default);
    ValueTask DeleteAsync(StoragePath path, CancellationToken cancellationToken = default);
}

public interface INativeMoveStorage
{
    ValueTask MoveFileAsync(StoragePath source, StoragePath destination, bool overwrite = false,
        CancellationToken cancellationToken = default);
}

internal static class StorageRules
{
    public static void FilePath(StoragePath path)
    {
        if (path.IsRoot) throw new ArgumentException("This operation requires a file path.", nameof(path));
    }

    public static long Limit(long? limit)
    {
        if (limit is < 0) throw new ArgumentOutOfRangeException(nameof(limit));
        return limit ?? long.MaxValue;
    }

    public static void RequireSeparateRoots(IPortalStorage first, IPortalStorage second)
    {
        if (ReferenceEquals(first, second) || first is LocalStorage local && second is LocalStorage other && local.Overlaps(other))
            throw new ArgumentException("Use distinct storage roots that do not overlap.");
    }

    public static NotSupportedException ReadOnly() => new("The storage is read-only.");
}
