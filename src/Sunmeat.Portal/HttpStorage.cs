using System.Net;
using System.Runtime.CompilerServices;

namespace Sunmeat.Portal;

/// <summary>Read individual files from an HTTPS base URL without following redirects.</summary>
public sealed class HttpStorage : IPortalStorage
{
    private readonly Uri root;
    private readonly HttpClient client;

    internal HttpStorage(Uri root, HttpMessageHandler? transport = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (!root.IsAbsoluteUri || root.Scheme != Uri.UriSchemeHttps || root.UserInfo.Length != 0 ||
            root.Query.Length != 0 || root.Fragment.Length != 0)
            throw new ArgumentException("Expected an absolute HTTPS base URL without credentials, query or fragment.", nameof(root));
        this.root = new Uri(root.AbsoluteUri.TrimEnd('/') + "/");
        client = new HttpClient(transport ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
    }

    public string Name => "https";
    public StorageCapabilities Capabilities => StorageCapabilities.Read;

    public async ValueTask<Stream> OpenReadAsync(StoragePath path, CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(HttpMethod.Get, path, cancellationToken).ConfigureAwait(false);
        try
        {
            response.EnsureSuccessStatusCode();
            return new OwnedStream(await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false), response);
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    public async ValueTask<StorageEntry?> GetInfoAsync(StoragePath path, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(HttpMethod.Head, path, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return new(path, false, response.Content.Headers.ContentLength ?? -1,
            response.Content.Headers.LastModified ?? DateTimeOffset.MinValue);
    }

    public async IAsyncEnumerable<StorageEntry> ListAsync(StoragePath path, StorageListOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Task.FromException(new NotSupportedException("HTTPS file URLs do not provide directory listings."))
            .ConfigureAwait(false);
        yield break;
    }

    public ValueTask WriteAsync(StoragePath path, Stream content, StorageWriteOptions? options = null,
        CancellationToken cancellationToken = default) => ValueTask.FromException(StorageRules.ReadOnly());
    public ValueTask CreateDirectoryAsync(StoragePath path, CancellationToken cancellationToken = default) =>
        ValueTask.FromException(StorageRules.ReadOnly());
    public ValueTask DeleteAsync(StoragePath path, CancellationToken cancellationToken = default) =>
        ValueTask.FromException(StorageRules.ReadOnly());

    public ValueTask DisposeAsync()
    {
        client.Dispose();
        return ValueTask.CompletedTask;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, StoragePath path, CancellationToken token)
    {
        StorageRules.FilePath(path);
        var escaped = string.Join('/', path.Value.Split('/').Select(Uri.EscapeDataString));
        using var request = new HttpRequestMessage(method, new Uri(root, escaped));
        return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
    }

    private sealed class OwnedStream(Stream input, HttpResponseMessage response) : Stream
    {
        public override bool CanRead => input.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => input.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => input.Read(buffer);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            input.ReadAsync(buffer, offset, count, cancellationToken);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            input.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) response.Dispose();
            base.Dispose(disposing);
        }
    }
}
