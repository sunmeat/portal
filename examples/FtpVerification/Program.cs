using System.Security.Authentication;
using FluentFTP.Exceptions;
using Sunmeat.Portal;
using Sunmeat.Portal.Ftp;

var port = ushort.Parse(args[0], System.Globalization.CultureInfo.InvariantCulture);
var transport = Enum.Parse<FtpTransport>(args[1]);
var mode = Enum.Parse<FtpPassiveMode>(args[2]);
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
var token = timeout.Token;

FtpStorageOptions Options(bool writable) => new()
{
    Host = args.Length > 3 && args[3] == "wrong-host" ? "localhost" : "127.0.0.1",
    Port = port,
    Username = "portal-test",
    Password = "local-fixture-password",
    Transport = transport,
    PassiveMode = mode,
    Root = "root",
    EnableWrites = writable,
};

if (args.Length > 3)
{
    try
    {
        await using var rejected = await FtpStorage.ConnectAsync(Options(false), token);
        throw new InvalidOperationException("Untrusted FTPS server was accepted.");
    }
    catch (Exception ex) when (ex is AuthenticationException || ex is FtpException { InnerException: AuthenticationException })
    {
        Console.WriteLine("Untrusted certificate rejected.");
        return;
    }
}

await using (var reader = await FtpStorage.ConnectAsync(Options(false), token))
    await MustFail<NotSupportedException>(() => reader.WriteTextAsync("forbidden", "file", cancellationToken: token).AsTask());

await using var ftp = await FtpStorage.ConnectAsync(Options(true), token);
await using var memory = Portal.Memory();
var progress = new ProgressLog();
var payload = new byte[200_000];
new Random(123).NextBytes(payload);
await memory.WriteBytesAsync("input.bin", payload, cancellationToken: token);
await memory.TransferAsync("input.bin", ftp, "data/input.bin", new(Progress: progress), token);
if (progress.Last != payload.Length) throw new InvalidOperationException($"Incomplete progress: {progress.Last}.");
var entry = await ftp.GetInfoAsync("data/input.bin", token);
if (entry?.Length != payload.Length) throw new InvalidOperationException("FTP metadata mismatch.");

await MustFail<IOException>(() => ftp.WriteTextAsync("data/input.bin", "clobber", cancellationToken: token).AsTask());
await MustFail<IOException>(() => ftp.WriteTextAsync("data/INPUT.bin", "clobber", cancellationToken: token).AsTask());
await MustFail<IOException>(() => ftp.WriteTextAsync("data/input.bin", "oversize",
    new(Overwrite: true, MaxBytes: 3), token).AsTask());
await MustFail<IOException>(() => ftp.DeleteAsync("data", token).AsTask());
using (var cancelUpload = CancellationTokenSource.CreateLinkedTokenSource(token))
{
    var cancelProgress = new ProgressLog(() => cancelUpload.Cancel());
    await MustFail<OperationCanceledException>(() => memory.TransferAsync("input.bin", ftp, "data/input.bin",
        new(Overwrite: true, Progress: cancelProgress), cancelUpload.Token).AsTask());
    if (cancelProgress.Last == 0) throw new InvalidOperationException("Upload was not canceled during transfer.");
}

await ftp.CopyAsync("data/input.bin", "data/copy.bin", cancellationToken: token);
await ftp.MoveAsync("data/copy.bin", "moved.bin", cancellationToken: token);
await ftp.TransferAsync("moved.bin", memory, "received.bin", cancellationToken: token);
var received = await memory.ReadBytesAsync("received.bin", cancellationToken: token);
if (!payload.AsSpan().SequenceEqual(received))
    throw new InvalidOperationException("FTP file contents changed.");

var entries = new HashSet<string>();
await foreach (var file in ftp.ListAsync(default, new(Recursive: true), token)) entries.Add(file.Path.Value);
if (!entries.SetEquals(["data", "data/input.bin", "moved.bin"]))
    throw new InvalidOperationException("Unexpected FTP listing.");

await ftp.WriteTextAsync("moved.bin", "replacement", new(Overwrite: true), token);
if (await ftp.ReadTextAsync("moved.bin", cancellationToken: token) != "replacement")
    throw new InvalidOperationException("Explicit replacement failed.");
await ftp.DeleteAsync("moved.bin", token);
await ftp.DeleteAsync("data/input.bin", token);
await ftp.DeleteAsync("data", token);
Console.WriteLine($"{transport} over {mode}: transfer, progress, rename, listing, and deletion verified.");

static async Task MustFail<T>(Func<Task> action) where T : Exception
{
    try { await action(); }
    catch (T) { return; }
    throw new InvalidOperationException($"Expected {typeof(T).Name}.");
}

sealed class ProgressLog(Action? afterProgress = null) : IProgress<long>
{
    public long Last { get; private set; }
    public void Report(long value)
    {
        Last = value;
        if (value > 0) afterProgress?.Invoke();
    }
}
