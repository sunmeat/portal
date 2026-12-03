using System.Net;
using Xunit;

namespace Sunmeat.Portal.Tests;

public sealed class ProviderTests
{
    [Fact]
    public async Task HttpsProviderUsesHeadAndStreamsEscapedPaths()
    {
        using var payload = new MemoryStream([1, 2, 3]);
        using var handler = new Transport((request, _) =>
        {
            Assert.Equal("https://example.test/base/space%20%23.bin", request.RequestUri?.AbsoluteUri);
            var response = new HttpResponseMessage(HttpStatusCode.OK);
            if (request.Method == HttpMethod.Head) response.Content.Headers.ContentLength = 3;
            else
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                response.Content = new StreamContent(payload);
            }
            return Task.FromResult(response);
        });
        await using var storage = new HttpStorage(new Uri("https://example.test/base"), handler);
        Assert.Equal(StorageCapabilities.Read, storage.Capabilities);
        Assert.Equal(3, (await storage.GetInfoAsync("space #.bin"))?.Length);
        Assert.Equal(new byte[] { 1, 2, 3 }, await storage.ReadBytesAsync("space #.bin"));
        Assert.False(payload.CanRead);
        await Assert.ThrowsAsync<NotSupportedException>(() => storage.DeleteAsync("space #.bin").AsTask());
    }

    [Fact]
    public async Task HttpsProviderRejectsRedirectResponses()
    {
        using var handler = new Transport((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect)));
        await using var storage = new HttpStorage(new Uri("https://example.test/"), handler);
        await Assert.ThrowsAsync<HttpRequestException>(() => storage.OpenReadAsync("file").AsTask());
        Assert.Throws<ArgumentException>(() => Portal.Http(new Uri("http://example.test/")));
    }

    [Fact]
    public async Task LocalWatcherReportsPublishedPath()
    {
        await using var storage = Portal.Temporary();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var changes = storage.WatchAsync(cancellationToken: timeout.Token).GetAsyncEnumerator();
        var first = changes.MoveNextAsync();
        await storage.WriteTextAsync("visible.txt", "payload", cancellationToken: timeout.Token);
        Assert.True(await first);
        Assert.Equal("visible.txt", changes.Current.Path.Value);
    }

    private sealed class Transport(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }
}
