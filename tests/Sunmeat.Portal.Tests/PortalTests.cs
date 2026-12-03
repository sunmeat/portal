using System.Text.Json.Serialization;
using Sunmeat.Portal;
using Xunit;

namespace Sunmeat.Portal.Tests;

public sealed class PortalTests
{
    [Theory]
    [InlineData("../escape")]
    [InlineData("/etc/file")]
    [InlineData("C:/file")]
    [InlineData("folder\\escape")]
    [InlineData("folder//escape")]
    [InlineData("folder/./escape")]
    [InlineData("folder/name.")]
    [InlineData("folder/COM1.txt")]
    [InlineData(".portal-stage-owned")]
    public void RejectsNonPortablePaths(string path) =>
        Assert.Throws<ArgumentException>(() => new StoragePath(path));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StorageContract(bool memory)
    {
        await using IPortalStorage storage = memory ? Portal.Memory() : Portal.Temporary();
        await storage.CreateDirectoryAsync("empty");
        await storage.WriteTextAsync("folder/hello.txt", "hello");
        Assert.Equal("hello", await storage.ReadTextAsync("folder/hello.txt"));
        Assert.True((await storage.GetInfoAsync("folder"))?.IsDirectory);
        Assert.Equal(5, (await storage.GetInfoAsync("folder/hello.txt"))?.Length);
        await Assert.ThrowsAnyAsync<IOException>(() => storage.WriteTextAsync("folder/hello.txt", "other").AsTask());
        Assert.Equal("hello", await storage.ReadTextAsync("folder/hello.txt"));
        await storage.CopyAsync("folder/hello.txt", "other/copy.txt");
        await storage.MoveAsync("other/copy.txt", "other/moved.txt");
        Assert.False(await storage.ExistsAsync("other/copy.txt"));
        Assert.Equal(await storage.Sha256Async("folder/hello.txt"), await storage.Sha256Async("other/moved.txt"));
        var matches = await storage.FindDuplicatesAsync();
        Assert.Equal(2, Assert.Single(matches).Count);
        var files = new List<StoragePath>();
        await foreach (var file in storage.SearchAsync(default, ".txt")) files.Add(file.Path);
        Assert.Equal(2, files.Count);
        await storage.DeleteAsync("other/moved.txt");
        await storage.DeleteAsync("empty");
        Assert.False(await storage.ExistsAsync("other/moved.txt"));
        Assert.False(await storage.ExistsAsync("empty"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedTransferLeavesSourceAndExistingDestination(bool memory)
    {
        await using var source = Portal.Temporary();
        await using IPortalStorage destination = memory ? Portal.Memory() : Portal.Temporary();
        await source.WriteTextAsync("source", "new data");
        await destination.WriteTextAsync("destination", "original");
        await Assert.ThrowsAsync<IOException>(() => source.TransferAsync("source", destination, "destination",
            new(Overwrite: true, MaxBytes: 3)).AsTask());
        Assert.Equal("new data", await source.ReadTextAsync("source"));
        Assert.Equal("original", await destination.ReadTextAsync("destination"));
    }

    [Fact]
    public async Task CrossStoreMoveDeletesSourceOnlyAfterDestinationCommit()
    {
        await using var source = Portal.Memory();
        await using var destination = Portal.Temporary();
        await source.WriteTextAsync("file", "original");
        await destination.WriteTextAsync("full", "keep");
        await Assert.ThrowsAnyAsync<IOException>(() => source.MoveToAsync("file", destination, "full").AsTask());
        Assert.Equal("original", await source.ReadTextAsync("file"));
        Assert.Equal("keep", await destination.ReadTextAsync("full"));
        await source.MoveToAsync("file", destination, "new");
        Assert.False(await source.ExistsAsync("file"));
        Assert.Equal("original", await destination.ReadTextAsync("new"));
    }

    [Fact]
    public async Task LocalAliasesCannotMoveAFileOntoItself()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            await using var source = Portal.Local(root.FullName);
            await using var alias = Portal.Local(root.FullName + Path.DirectorySeparatorChar);
            await using var nested = Portal.Local(Path.Combine(root.FullName, "backup"));
            await source.WriteTextAsync("value", "keep");
            await Assert.ThrowsAsync<IOException>(() => source.MoveToAsync("value", alias, "value",
                new(Overwrite: true)).AsTask());
            await Assert.ThrowsAsync<ArgumentException>(() => StorageBackup.CreateAsync(source, nested).AsTask());
            Assert.Equal("keep", await source.ReadTextAsync("value"));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task CanceledStreamingReplacementIsNotCommitted()
    {
        await using var storage = Portal.Temporary();
        await storage.WriteTextAsync("existing", "original");
        using var data = new MemoryStream(new byte[128 * 1024]);
        using var cancellation = new CancellationTokenSource();
        var progress = new CallbackProgress(bytes =>
        {
            Assert.Equal(65536, bytes);
            cancellation.Cancel();
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => storage.WriteAsync("existing", data,
            new(Overwrite: true, Progress: progress), cancellation.Token).AsTask());
        Assert.Equal("original", await storage.ReadTextAsync("existing"));
    }

    [Fact]
    public async Task LocalStorageKeepsLinksOutOfItsRoot()
    {
        if (OperatingSystem.IsWindows()) return; // Windows symlink creation can require privileges.
        var root = Directory.CreateTempSubdirectory();
        var outside = Directory.CreateTempSubdirectory();
        try
        {
            await using var storage = Portal.Local(root.FullName);
            File.WriteAllText(Path.Combine(outside.FullName, "secret"), "outside");
            Directory.CreateSymbolicLink(Path.Combine(root.FullName, "link"), outside.FullName);
            await Assert.ThrowsAsync<IOException>(() => storage.ReadTextAsync("link/secret").AsTask());
            await Assert.ThrowsAsync<IOException>(() => storage.WriteTextAsync("link/secret", "mutated").AsTask());
            Assert.Equal("outside", File.ReadAllText(Path.Combine(outside.FullName, "secret")));
        }
        finally
        {
            root.Delete(recursive: true);
            outside.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ReadOnlyMountIsReadableButCannotMutate()
    {
        await using var storage = Portal.Memory();
        await storage.WriteTextAsync("value", "one");
        await using var view = Portal.ReadOnly(storage);
        var mounts = new MountTable();
        mounts.Mount("public", view);
        var (reader, path) = mounts.Resolve("public/value");
        Assert.Equal("one", await reader.ReadTextAsync(path));
        Assert.False(reader.Capabilities.HasFlag(StorageCapabilities.Write));
        await Assert.ThrowsAsync<NotSupportedException>(() => reader.DeleteAsync(path).AsTask());
        await Assert.ThrowsAsync<NotSupportedException>(() => reader.WriteTextAsync(path, "two").AsTask());
    }

    [Fact]
    public async Task JsonRoundTripsWithExplicitMetadata()
    {
        await using var storage = Portal.Memory();
        await storage.WriteJsonAsync("item.json", new Item("test"), TestJson.Default.Item);
        Assert.Equal(new Item("test"), await storage.ReadJsonAsync("item.json", TestJson.Default.Item));
    }

    [Fact]
    public async Task SyncPreviewMakesNoChangesAndNeverDeletesOrOverwrites()
    {
        await using var source = Portal.Memory();
        await using var destination = Portal.Temporary();
        await source.CreateDirectoryAsync("empty");
        await source.WriteTextAsync("new", "new");
        await source.WriteTextAsync("shared", "changed");
        await destination.WriteTextAsync("shared", "initial");
        await destination.WriteTextAsync("extra", "keep");
        var plan = await StorageSync.PreviewAsync(source, destination);
        Assert.False(await destination.ExistsAsync("new"));
        Assert.Equal(SyncKind.Conflict, plan.Changes.Single(change => change.Path.Value == "shared").Kind);
        await Assert.ThrowsAsync<IOException>(() => StorageSync.ApplyAsync(plan).AsTask());
        Assert.False(await destination.ExistsAsync("empty"));
        await StorageSync.ApplyAsync(plan, skipConflicts: true);
        Assert.True(await destination.ExistsAsync("empty"));
        Assert.Equal("new", await destination.ReadTextAsync("new"));
        Assert.Equal("initial", await destination.ReadTextAsync("shared"));
        Assert.Equal("keep", await destination.ReadTextAsync("extra"));
    }

    [Fact]
    public async Task StaleSyncPlanCannotOverwriteNewDestination()
    {
        await using var source = Portal.Memory();
        await using var target = Portal.Memory();
        await source.WriteTextAsync("file", "copy");
        var plan = await StorageSync.PreviewAsync(source, target);
        await target.WriteTextAsync("file", "keep");
        await Assert.ThrowsAsync<IOException>(() => StorageSync.ApplyAsync(plan).AsTask());
        Assert.Equal("keep", await target.ReadTextAsync("file"));
    }

    [Fact]
    public async Task BackupRestoresFilesAndEmptyDirectoriesAndRejectsCorruptData()
    {
        await using var source = Portal.Temporary();
        await using var archive = Portal.Temporary();
        await using var restored = Portal.Memory();
        await source.WriteTextAsync("folder/value.txt", "saved");
        await source.CreateDirectoryAsync("empty");
        var id = await StorageBackup.CreateAsync(source, archive);
        var manifest = await StorageBackup.VerifyAsync(archive, id);
        Assert.Equal(3, manifest.Entries.Count);
        await StorageBackup.RestoreAsync(archive, id, restored);
        Assert.Equal("saved", await restored.ReadTextAsync("folder/value.txt"));
        Assert.True((await restored.GetInfoAsync("empty"))?.IsDirectory);
        await Assert.ThrowsAsync<IOException>(() => StorageBackup.RestoreAsync(archive, id, restored).AsTask());
        await archive.WriteTextAsync($"snapshots/{id:N}/files/folder/value.txt", "wrong", new(Overwrite: true));
        await using var untouched = Portal.Memory();
        await Assert.ThrowsAsync<InvalidDataException>(() => StorageBackup.RestoreAsync(archive, id, untouched).AsTask());
        Assert.False(await untouched.ExistsAsync("empty"));
        Assert.False(await untouched.ExistsAsync("folder/value.txt"));
    }

    private sealed class CallbackProgress(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }
}

public sealed record Item(string Name);

[JsonSerializable(typeof(Item))]
internal partial class TestJson : System.Text.Json.Serialization.JsonSerializerContext;
