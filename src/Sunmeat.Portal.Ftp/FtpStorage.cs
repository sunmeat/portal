using System.Runtime.CompilerServices;
using System.Security.Authentication;
using FluentFTP;
using FluentFTP.Exceptions;

namespace Sunmeat.Portal.Ftp;

public sealed class FtpStorage : IPortalStorage, INativeMoveStorage
{
    private readonly FtpStorageOptions options;
    private readonly SemaphoreSlim gate = new(1);
    private AsyncFtpClient? session;
    private bool disposed;

    private FtpStorage(FtpStorageOptions options) => this.options = options;

    public static async ValueTask<FtpStorage> ConnectAsync(FtpStorageOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.Host) || Uri.CheckHostName(options.Host) == UriHostNameType.Unknown)
            throw new ArgumentException("Expected an FTP server host name or IP address.", nameof(options));
        if (string.IsNullOrEmpty(options.Username) || options.Password is null ||
            options.Username.Any(char.IsControl) || options.Password.Any(char.IsControl))
            throw new ArgumentException("Credentials must not contain control characters.", nameof(options));
        if (!Enum.IsDefined(options.Transport) || !Enum.IsDefined(options.PassiveMode) ||
            options.Port == 0 || options.MaxListingEntries <= 0)
            throw new ArgumentOutOfRangeException(nameof(options));

        var storage = new FtpStorage(options);
        try
        {
            await storage.UseAsync(async (client, token) =>
            {
                await storage.RequireDirectoryAsync(client, default, token).ConfigureAwait(false);
                return true;
            }, cancellationToken).ConfigureAwait(false);
            return storage;
        }
        catch
        {
            await storage.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public string Name => options.Transport == FtpTransport.PlainFtp ? "ftp" : "ftps";
    public StringComparer PathComparer => StringComparer.OrdinalIgnoreCase;
    public StorageCapabilities Capabilities => StorageCapabilities.Read | StorageCapabilities.List |
        (options.EnableWrites
            ? StorageCapabilities.Write | StorageCapabilities.Directories | StorageCapabilities.NativeMove
            : StorageCapabilities.None);

    public async ValueTask<Stream> OpenReadAsync(StoragePath path, CancellationToken cancellationToken = default)
    {
        StorageRules.FilePath(path);
        var client = await UseAsync((_, token) => ConnectClientAsync(token), cancellationToken).ConfigureAwait(false);
        try
        {
            if (await InfoAsync(client, path, cancellationToken).ConfigureAwait(false) is not { IsDirectory: false })
                throw new FileNotFoundException("FTP file does not exist.", path.Value);
            var stream = await client.OpenRead(Remote(path), checkIfFileExists: false, token: cancellationToken)
                .ConfigureAwait(false);
            return new FtpReadStream(stream, client);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public async ValueTask WriteAsync(StoragePath path, Stream content, StorageWriteOptions? writeOptions = null,
        CancellationToken cancellationToken = default)
    {
        RequireWrite();
        ArgumentNullException.ThrowIfNull(content);
        StorageRules.FilePath(path);
        var limit = StorageRules.Limit(writeOptions?.MaxBytes);
        await UseAsync(async (client, token) =>
        {
            await CheckDestinationAsync(client, path, writeOptions?.Overwrite == true, token).ConfigureAwait(false);
            await EnsureDirectoryAsync(client, path.Parent, token).ConfigureAwait(false);
            var staging = Remote(path.Parent).TrimEnd('/') + "/" +
                StoragePath.StagePrefix + Guid.NewGuid().ToString("N");
            try
            {
                await using var temporary = Portal.Temporary();
                await temporary.WriteAsync("upload", content, new(MaxBytes: limit), token).ConfigureAwait(false);
                await using var input = await temporary.OpenReadAsync("upload", token).ConfigureAwait(false);
                IProgress<FtpProgress>? progress = writeOptions?.Progress is { } report ? new TransferProgress(report) : null;
                var result = await client.UploadStream(input, staging, FtpRemoteExists.NoCheck, progress: progress, token: token)
                    .ConfigureAwait(false);
                if (result != FtpStatus.Success ||
                    await client.GetFileSize(staging, -1, token).ConfigureAwait(false) != input.Length)
                    throw new IOException("FTP did not confirm the complete staged upload.");
                await CheckDestinationAsync(client, path, writeOptions?.Overwrite == true, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                // Do not interrupt the rename once it starts or substitute a destructive delete-and-rename.
                await client.Rename(staging, Remote(path), CancellationToken.None).ConfigureAwait(false);
                return true;
            }
            catch
            {
                // A failed transfer can leave a pending reply. Clean up over a fresh control connection.
                await RemoveStagedFileAsync(staging).ConfigureAwait(false);
                throw;
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    public ValueTask<StorageEntry?> GetInfoAsync(StoragePath path, CancellationToken cancellationToken = default) =>
        UseAsync((client, token) => InfoAsync(client, path, token), cancellationToken);

    public async IAsyncEnumerable<StorageEntry> ListAsync(StoragePath path, StorageListOptions? listOptions = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var pending = new Stack<StoragePath>();
        pending.Push(path);
        var count = 0;
        while (pending.TryPop(out var directory))
        {
            var entries = await UseAsync(async (client, token) =>
            {
                await RequireDirectoryAsync(client, directory, token).ConfigureAwait(false);
                return await ReadDirectoryAsync(client, directory, token).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);

            foreach (var item in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (++count > options.MaxListingEntries) throw new IOException("FTP listing entry limit exceeded.");
                yield return item;
                if (item.IsDirectory && listOptions?.Recursive == true) pending.Push(item.Path);
            }
        }
    }

    public async ValueTask CreateDirectoryAsync(StoragePath path, CancellationToken cancellationToken = default)
    {
        RequireWrite();
        await UseAsync(async (client, token) =>
        {
            await EnsureDirectoryAsync(client, path, token).ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DeleteAsync(StoragePath path, CancellationToken cancellationToken = default)
    {
        RequireWrite();
        StorageRules.FilePath(path);
        await UseAsync(async (client, token) =>
        {
            var entry = await InfoAsync(client, path, token).ConfigureAwait(false);
            if (entry is { IsDirectory: true })
            {
                var reply = await client.Execute("RMD " + Remote(path), token).ConfigureAwait(false);
                if (!reply.Success) throw new IOException("FTP refused to remove the directory.");
            }
            else if (entry is not null)
                await client.DeleteFile(Remote(path), token).ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask MoveFileAsync(StoragePath source, StoragePath destination, bool overwrite = false,
        CancellationToken cancellationToken = default)
    {
        RequireWrite();
        StorageRules.FilePath(source);
        StorageRules.FilePath(destination);
        if (PathComparer.Equals(source.Value, destination.Value)) throw new IOException("Source and destination are the same.");
        await UseAsync(async (client, token) =>
        {
            if (await InfoAsync(client, source, token).ConfigureAwait(false) is not { IsDirectory: false })
                throw new FileNotFoundException("FTP source file does not exist.", source.Value);
            await CheckDestinationAsync(client, destination, overwrite, token).ConfigureAwait(false);
            await EnsureDirectoryAsync(client, destination.Parent, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            await client.Rename(Remote(source), Remote(destination), CancellationToken.None).ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            disposed = true;
            session?.Dispose();
            session = null;
        }
        finally { gate.Release(); }
    }

    private async ValueTask<T> UseAsync<T>(Func<AsyncFtpClient, CancellationToken, Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (session?.IsConnected != true)
            {
                session?.Dispose();
                session = await ConnectClientAsync(token).ConfigureAwait(false);
            }
            return await operation(session, token).ConfigureAwait(false);
        }
        catch
        {
            session?.Dispose();
            session = null;
            throw;
        }
        finally { gate.Release(); }
    }

    private async Task<AsyncFtpClient> ConnectClientAsync(CancellationToken token)
    {
        var config = new FtpConfig
        {
            EncryptionMode = options.Transport switch
            {
                FtpTransport.ExplicitTls => FtpEncryptionMode.Explicit,
                FtpTransport.ImplicitTls => FtpEncryptionMode.Implicit,
                _ => FtpEncryptionMode.None,
            },
            SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            DataConnectionEncryption = true,
            ValidateAnyCertificate = false,
            DataConnectionType = options.PassiveMode == FtpPassiveMode.Extended
                ? FtpDataConnectionType.EPSV : FtpDataConnectionType.PASVEX,
            ConnectTimeout = 10_000,
            ReadTimeout = 15_000,
            DataConnectionConnectTimeout = 10_000,
            DataConnectionReadTimeout = 15_000,
        };
        var port = options.Port ?? (ushort)(options.Transport == FtpTransport.ImplicitTls ? 990 : 21);
        var client = new AsyncFtpClient(options.Host, options.Username, options.Password, port, config);
        try
        {
            await client.Connect(token).ConfigureAwait(false);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private async Task<StorageEntry?> InfoAsync(AsyncFtpClient client, StoragePath path, CancellationToken token)
    {
        if (path.IsRoot)
        {
            await RequireDirectoryAsync(client, path, token).ConfigureAwait(false);
            return new(path, true, 0, DateTimeOffset.MinValue);
        }

        var parent = path.Parent;
        if (!parent.IsRoot && await InfoAsync(client, parent, token).ConfigureAwait(false) is not { IsDirectory: true })
            return null;
        var entry = (await ReadDirectoryAsync(client, parent, token, rejectLink: path).ConfigureAwait(false))
            .SingleOrDefault(item => PathComparer.Equals(item.Path.Value, path.Value));
        if (entry is not null && entry.Path != path)
            throw new IOException("FTP path collides with an existing path of different case.");
        return entry;
    }

    private async Task RequireDirectoryAsync(AsyncFtpClient client, StoragePath path, CancellationToken token)
    {
        if (path.IsRoot ? !await client.DirectoryExists(Remote(path), token).ConfigureAwait(false)
            : await InfoAsync(client, path, token).ConfigureAwait(false) is not { IsDirectory: true })
            throw new DirectoryNotFoundException(path.Value);
    }

    private async Task<IReadOnlyList<StorageEntry>> ReadDirectoryAsync(AsyncFtpClient client, StoragePath directory,
        CancellationToken token, StoragePath? rejectLink = null)
    {
        var items = new List<StorageEntry>();
        var seen = 0;
        await foreach (var entry in client.GetListingEnumerable(Remote(directory), token: token)
            .WithCancellation(token).ConfigureAwait(false))
        {
            if (++seen > options.MaxListingEntries) throw new IOException("FTP listing entry limit exceeded.");
            if (entry.Name.Contains('/')) continue;
            StoragePath name;
            try { name = new(entry.Name); }
            catch (ArgumentException) { continue; }
            if (name.IsRoot) continue;
            var path = directory.Combine(name);
            if (entry.Type == FtpObjectType.Link)
            {
                if (rejectLink is { } target && PathComparer.Equals(path.Value, target.Value)) throw new IOException("FTP symbolic links are not supported.");
                continue;
            }
            var isDirectory = entry.Type == FtpObjectType.Directory;
            var modified = entry.Modified == DateTime.MinValue ? DateTimeOffset.MinValue
                : new DateTimeOffset(DateTime.SpecifyKind(entry.Modified, DateTimeKind.Utc));
            items.Add(new(path, isDirectory, isDirectory ? 0 : entry.Size, modified));
        }
        return items;
    }

    private async Task EnsureDirectoryAsync(AsyncFtpClient client, StoragePath path, CancellationToken token)
    {
        if (path.IsRoot) return;
        var current = await InfoAsync(client, path, token).ConfigureAwait(false);
        if (current is { IsDirectory: true }) return;
        if (current is not null) throw new IOException("FTP parent path is a file.");
        await EnsureDirectoryAsync(client, path.Parent, token).ConfigureAwait(false);
        await client.CreateDirectory(Remote(path), force: false, token: token).ConfigureAwait(false);
    }

    private async Task CheckDestinationAsync(AsyncFtpClient client, StoragePath path, bool overwrite, CancellationToken token)
    {
        var current = await InfoAsync(client, path, token).ConfigureAwait(false);
        if (current is not null && (current.IsDirectory || !overwrite))
            throw new IOException("FTP destination already exists.");
    }

    private async Task RemoveStagedFileAsync(string path)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            using var cleanup = await ConnectClientAsync(timeout.Token).ConfigureAwait(false);
            if (await cleanup.FileExists(path, timeout.Token).ConfigureAwait(false))
                await cleanup.DeleteFile(path, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or FtpException or OperationCanceledException or
            TimeoutException or System.Net.Sockets.SocketException or AuthenticationException)
        {
            // A dropped connection can leave a staging file for the server operator.
        }
    }

    private void RequireWrite()
    {
        if (!options.EnableWrites) throw StorageRules.ReadOnly();
    }

    private string Remote(StoragePath path) => "/" + options.Root.Combine(path).Value;

    private sealed class TransferProgress(IProgress<long> report) : IProgress<FtpProgress>
    {
        public void Report(FtpProgress update) => report.Report(update.TransferredBytes);
    }
}
