using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Sunmeat.Portal;

public static class Portal
{
    public static LocalStorage Local(string root) => new(root);
    public static LocalStorage Temporary() => new(Directory.CreateTempSubdirectory("sunmeat-portal-").FullName, true);
    public static HttpStorage Http(Uri root) => new(root);
    public static MemoryStorage Memory(long capacityBytes = 64 * 1024 * 1024) => new(capacityBytes);
    public static IPortalStorage ReadOnly(IPortalStorage storage, bool ownsStorage = false) =>
        new ReadOnlyStorage(storage, ownsStorage);

    public static async ValueTask WriteTextAsync(StoragePath path, string text, StorageWriteOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        await using var storage = Local(".");
        await storage.WriteTextAsync(path, text, options, cancellationToken).ConfigureAwait(false);
    }

    public static async ValueTask<string> ReadTextAsync(StoragePath path, CancellationToken cancellationToken = default)
    {
        await using var storage = Local(".");
        return await storage.ReadTextAsync(path, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public static async ValueTask<bool> ExistsAsync(StoragePath path, CancellationToken cancellationToken = default)
    {
        await using var storage = Local(".");
        return await storage.ExistsAsync(path, cancellationToken).ConfigureAwait(false);
    }

    public static async ValueTask CopyAsync(StoragePath source, StoragePath destination, bool overwrite = false,
        CancellationToken cancellationToken = default)
    {
        await using var storage = Local(".");
        await storage.CopyAsync(source, destination, overwrite, cancellationToken).ConfigureAwait(false);
    }
}

public static class StorageExtensions
{
    public const int DefaultBufferLimit = 16 * 1024 * 1024;

    public static async ValueTask<bool> ExistsAsync(this IPortalStorage storage, StoragePath path,
        CancellationToken cancellationToken = default) =>
        await storage.GetInfoAsync(path, cancellationToken).ConfigureAwait(false) is not null;

    public static async ValueTask<byte[]> ReadBytesAsync(this IPortalStorage storage, StoragePath path,
        int maxBytes = DefaultBufferLimit, CancellationToken cancellationToken = default)
    {
        var limit = StorageRules.Limit(maxBytes);
        await using var input = await storage.OpenReadAsync(path, cancellationToken).ConfigureAwait(false);
        using var output = new MemoryStream();
        await PortalStreams.CopyAsync(input, output, limit, cancellationToken).ConfigureAwait(false);
        return output.ToArray();
    }

    public static async ValueTask<string> ReadTextAsync(this IPortalStorage storage, StoragePath path,
        int maxBytes = DefaultBufferLimit, CancellationToken cancellationToken = default) =>
        Encoding.UTF8.GetString(await storage.ReadBytesAsync(path, maxBytes, cancellationToken).ConfigureAwait(false));

    public static async ValueTask WriteBytesAsync(this IPortalStorage storage, StoragePath path, byte[] bytes,
        StorageWriteOptions? options = null, CancellationToken cancellationToken = default)
    {
        using var input = new MemoryStream(bytes, writable: false);
        await storage.WriteAsync(path, input, options, cancellationToken).ConfigureAwait(false);
    }

    public static ValueTask WriteTextAsync(this IPortalStorage storage, StoragePath path, string text,
        StorageWriteOptions? options = null, CancellationToken cancellationToken = default) =>
        storage.WriteBytesAsync(path, Encoding.UTF8.GetBytes(text), options, cancellationToken);

    public static async ValueTask<T?> ReadJsonAsync<T>(this IPortalStorage storage, StoragePath path,
        JsonTypeInfo<T> jsonType, int maxBytes = DefaultBufferLimit, CancellationToken cancellationToken = default) =>
        JsonSerializer.Deserialize(await storage.ReadBytesAsync(path, maxBytes, cancellationToken).ConfigureAwait(false), jsonType);

    public static ValueTask WriteJsonAsync<T>(this IPortalStorage storage, StoragePath path, T value,
        JsonTypeInfo<T> jsonType, StorageWriteOptions? options = null, CancellationToken cancellationToken = default) =>
        storage.WriteBytesAsync(path, JsonSerializer.SerializeToUtf8Bytes(value, jsonType), options, cancellationToken);

    public static async ValueTask TransferAsync(this IPortalStorage source, StoragePath from, IPortalStorage destination,
        StoragePath to, StorageWriteOptions? options = null, CancellationToken cancellationToken = default)
    {
        if ((ReferenceEquals(source, destination) && source.PathComparer.Equals(from.Value, to.Value)) ||
            (source is LocalStorage local && destination is LocalStorage other && local.IsSameFile(from, other, to)))
            throw new IOException("Source and destination are the same.");
        await using var input = await source.OpenReadAsync(from, cancellationToken).ConfigureAwait(false);
        await destination.WriteAsync(to, input, options, cancellationToken).ConfigureAwait(false);
    }

    public static ValueTask CopyAsync(this IPortalStorage storage, StoragePath source, StoragePath destination,
        bool overwrite = false, CancellationToken cancellationToken = default) =>
        storage.TransferAsync(source, storage, destination, new(overwrite), cancellationToken);

    public static async ValueTask MoveAsync(this IPortalStorage storage, StoragePath source, StoragePath destination,
        bool overwrite = false, CancellationToken cancellationToken = default)
    {
        if (storage is INativeMoveStorage native)
            await native.MoveFileAsync(source, destination, overwrite, cancellationToken).ConfigureAwait(false);
        else
            await storage.MoveToAsync(source, storage, destination, new(overwrite), cancellationToken)
                .ConfigureAwait(false);
    }

    public static async ValueTask MoveToAsync(this IPortalStorage source, StoragePath from, IPortalStorage destination,
        StoragePath to, StorageWriteOptions? options = null, CancellationToken cancellationToken = default)
    {
        if (!source.Capabilities.HasFlag(StorageCapabilities.Write))
            throw new NotSupportedException("The source storage does not support deletion.");
        await source.TransferAsync(from, destination, to, options, cancellationToken).ConfigureAwait(false);
        await source.DeleteAsync(from, cancellationToken).ConfigureAwait(false);
    }

    public static async ValueTask<string> Sha256Async(this IPortalStorage storage, StoragePath path,
        CancellationToken cancellationToken = default)
    {
        await using var input = await storage.OpenReadAsync(path, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(await SHA256.HashDataAsync(input, cancellationToken).ConfigureAwait(false));
    }
}

internal static class PortalStreams
{
    public static async ValueTask CopyAsync(Stream input, Stream output, long limit, CancellationToken cancellationToken,
        IProgress<long>? progress = null)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(65536);
        long total = 0;
        try
        {
            while (true)
            {
                var count = await input.ReadAsync(buffer.AsMemory(0, 65536), cancellationToken).ConfigureAwait(false);
                if (count == 0) break;
                if (count > limit - total) throw new IOException("The configured byte limit was exceeded.");
                await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                total += count;
                progress?.Report(total);
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer, clearArray: true); }
    }
}

internal sealed class ReadOnlyStorage(IPortalStorage storage, bool ownsStorage) : IPortalStorage
{
    public string Name => storage.Name + " (read-only)";
    public StorageCapabilities Capabilities => storage.Capabilities &
        (StorageCapabilities.Read | StorageCapabilities.List | StorageCapabilities.SeekableRead);
    public StringComparer PathComparer => storage.PathComparer;
    public ValueTask<Stream> OpenReadAsync(StoragePath path, CancellationToken cancellationToken = default) =>
        storage.OpenReadAsync(path, cancellationToken);
    public ValueTask<StorageEntry?> GetInfoAsync(StoragePath path, CancellationToken cancellationToken = default) =>
        storage.GetInfoAsync(path, cancellationToken);
    public IAsyncEnumerable<StorageEntry> ListAsync(StoragePath path, StorageListOptions? options = null,
        CancellationToken cancellationToken = default) => storage.ListAsync(path, options, cancellationToken);
    public ValueTask WriteAsync(StoragePath path, Stream content, StorageWriteOptions? options = null,
        CancellationToken cancellationToken = default) => ValueTask.FromException(StorageRules.ReadOnly());
    public ValueTask CreateDirectoryAsync(StoragePath path, CancellationToken cancellationToken = default) =>
        ValueTask.FromException(StorageRules.ReadOnly());
    public ValueTask DeleteAsync(StoragePath path, CancellationToken cancellationToken = default) =>
        ValueTask.FromException(StorageRules.ReadOnly());
    public ValueTask DisposeAsync() => ownsStorage ? storage.DisposeAsync() : ValueTask.CompletedTask;
}
