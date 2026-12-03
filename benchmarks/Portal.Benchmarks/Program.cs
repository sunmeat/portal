using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using Sunmeat.Portal;

BenchmarkSwitcher.FromAssembly(typeof(TransferBenchmarks).Assembly).Run(args);

[MemoryDiagnoser]
public class TransferBenchmarks
{
    private LocalStorage storage = null!;
    private byte[] data = null!;

    [Params(4096, 1048576)]
    public int Size { get; set; }

    [GlobalSetup]
    public async Task Setup()
    {
        storage = Portal.Temporary();
        data = new byte[Size];
        await storage.WriteBytesAsync("source", data);
    }

    [Benchmark]
    public Task StreamingCopy() => storage.CopyAsync("source", "destination", overwrite: true).AsTask();

    [Benchmark]
    public Task<string> Sha256() => storage.Sha256Async("source").AsTask();

    [GlobalCleanup]
    public Task Cleanup() => storage.DisposeAsync().AsTask();
}
