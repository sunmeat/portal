using System.Text.Json.Serialization;

namespace Sunmeat.Portal;

public sealed record BackupEntry(string Path, bool IsDirectory, long Size, string? Sha256);
public sealed record BackupManifest(int Format, IReadOnlyList<BackupEntry> Entries);

[JsonSerializable(typeof(BackupManifest))]
internal partial class BackupJson : JsonSerializerContext;

public static class StorageBackup
{
    private const int ManifestLimit = 4 * 1024 * 1024;
    private const int EntryLimit = 10_000;

    public static async ValueTask<Guid> CreateAsync(IPortalStorage source, IPortalStorage backup,
        CancellationToken cancellationToken = default)
    {
        StorageRules.RequireSeparateRoots(source, backup);
        var snapshot = await StorageOperations.SnapshotAsync(source, default, EntryLimit, cancellationToken).ConfigureAwait(false);
        var entries = new List<BackupEntry>();
        var id = Guid.NewGuid();
        var root = SnapshotRoot(id);
        var files = root.Combine("files");
        var paths = new HashSet<string>(backup.PathComparer);
        foreach (var entry in snapshot)
        {
            if (!paths.Add(entry.Path.Value)) throw new IOException("Source paths collide on backup storage.");
            if (entry.IsDirectory)
            {
                entries.Add(new(entry.Path.Value, true, 0, null));
                continue;
            }

            var destination = files.Combine(entry.Path);
            await source.TransferAsync(entry.Path, backup, destination, cancellationToken: cancellationToken).ConfigureAwait(false);
            var info = await backup.GetInfoAsync(destination, cancellationToken).ConfigureAwait(false)
                ?? throw new IOException("Backup file disappeared before verification.");
            var hash = await backup.Sha256Async(destination, cancellationToken).ConfigureAwait(false);
            entries.Add(new(entry.Path.Value, false, info.Length, hash));
        }
        await backup.WriteJsonAsync(root.Combine("manifest.json"), new BackupManifest(1, entries),
            BackupJson.Default.BackupManifest, new(MaxBytes: ManifestLimit), cancellationToken).ConfigureAwait(false);
        return id;
    }

    public static async ValueTask<BackupManifest> VerifyAsync(IPortalStorage backup, Guid id,
        CancellationToken cancellationToken = default)
    {
        var root = SnapshotRoot(id);
        var manifest = await backup.ReadJsonAsync(root.Combine("manifest.json"), BackupJson.Default.BackupManifest,
            ManifestLimit, cancellationToken).ConfigureAwait(false);
        if (manifest is not { Format: 1, Entries.Count: <= EntryLimit })
            throw new InvalidDataException("Unsupported or oversized backup manifest.");

        var paths = new Dictionary<string, bool>(backup.PathComparer);
        foreach (var entry in manifest.Entries)
        {
            if (entry is null || string.IsNullOrEmpty(entry.Path) || entry.Size < 0 ||
                (entry.IsDirectory ? entry.Size != 0 || entry.Sha256 is not null :
                    entry.Sha256 is not { Length: 64 } || !entry.Sha256.All(Uri.IsHexDigit)) ||
                !paths.TryAdd(new StoragePath(entry.Path).Value, entry.IsDirectory))
                throw new InvalidDataException("Invalid backup entry.");
        }
        foreach (var entry in manifest.Entries)
        {
            var parent = new StoragePath(entry.Path).Parent;
            while (!parent.IsRoot)
            {
                if (paths.TryGetValue(parent.Value, out var directory) && !directory)
                    throw new InvalidDataException("A manifest entry has a file as its parent.");
                parent = parent.Parent;
            }
            if (entry.IsDirectory) continue;
            await CheckFileAsync(backup, root.Combine("files").Combine(entry.Path), entry, cancellationToken).ConfigureAwait(false);
        }
        return manifest;
    }

    public static async ValueTask RestoreAsync(IPortalStorage backup, Guid id, IPortalStorage destination,
        bool overwrite = false, CancellationToken cancellationToken = default)
    {
        StorageRules.RequireSeparateRoots(backup, destination);
        var manifest = await VerifyAsync(backup, id, cancellationToken).ConfigureAwait(false);
        var paths = new Dictionary<string, bool>(destination.PathComparer);
        foreach (var entry in manifest.Entries)
            if (!paths.TryAdd(entry.Path, entry.IsDirectory))
                throw new IOException("Manifest paths collide on destination storage.");
        foreach (var entry in manifest.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = new StoragePath(entry.Path);
            var info = await destination.GetInfoAsync(path, cancellationToken).ConfigureAwait(false);
            if (info is not null && (info.IsDirectory != entry.IsDirectory || (!entry.IsDirectory && !overwrite)))
                throw new IOException($"Restore destination has a conflict: {path}.");
            for (var parent = path.Parent; !parent.IsRoot; parent = parent.Parent)
            {
                if (paths.TryGetValue(parent.Value, out var isDirectory) && !isDirectory ||
                    await destination.GetInfoAsync(parent, cancellationToken).ConfigureAwait(false) is { IsDirectory: false })
                    throw new IOException($"Restore parent is a file: {parent}.");
            }
        }

        await using var staging = Portal.Temporary();
        var files = SnapshotRoot(id).Combine("files");
        foreach (var entry in manifest.Entries)
        {
            if (entry.IsDirectory)
            {
                await destination.CreateDirectoryAsync(entry.Path, cancellationToken).ConfigureAwait(false);
                continue;
            }

            // Recheck the staged bytes, so a change in backup storage after preflight cannot publish corrupt data.
            await backup.TransferAsync(files.Combine(entry.Path), staging, "file",
                new(MaxBytes: entry.Size), cancellationToken).ConfigureAwait(false);
            await CheckFileAsync(staging, "file", entry, cancellationToken).ConfigureAwait(false);
            await staging.TransferAsync("file", destination, entry.Path, new(overwrite), cancellationToken)
                .ConfigureAwait(false);
            await staging.DeleteAsync("file", cancellationToken).ConfigureAwait(false);
        }
    }

    private static StoragePath SnapshotRoot(Guid id) => new("snapshots/" + id.ToString("N"));

    private static async ValueTask CheckFileAsync(IPortalStorage storage, StoragePath path, BackupEntry entry,
        CancellationToken cancellationToken)
    {
        var info = await storage.GetInfoAsync(path, cancellationToken).ConfigureAwait(false);
        if (info is not { IsDirectory: false } || info.Length != entry.Size ||
            !string.Equals(await storage.Sha256Async(path, cancellationToken).ConfigureAwait(false),
                entry.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Backup integrity check failed: {entry.Path}.");
    }
}
