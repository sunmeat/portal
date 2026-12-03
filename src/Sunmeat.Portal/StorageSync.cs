namespace Sunmeat.Portal;

public enum SyncKind { CreateDirectory, Copy, Conflict }

public sealed record SyncChange(StoragePath Path, SyncKind Kind, string? Reason = null);

public sealed class SyncPlan
{
    internal SyncPlan(IPortalStorage source, IPortalStorage destination, IReadOnlyList<SyncChange> changes)
    {
        Source = source;
        Destination = destination;
        Changes = changes;
    }

    internal IPortalStorage Source { get; }
    internal IPortalStorage Destination { get; }
    public IReadOnlyList<SyncChange> Changes { get; }
}

public static class StorageSync
{
    /// <summary>Plans an additive one-way sync. Different existing files are conflicts.</summary>
    public static async ValueTask<SyncPlan> PreviewAsync(IPortalStorage source, IPortalStorage destination,
        int maxEntries = 10_000, CancellationToken cancellationToken = default)
    {
        StorageRules.RequireSeparateRoots(source, destination);
        var files = await StorageOperations.SnapshotAsync(source, default, maxEntries, cancellationToken).ConfigureAwait(false);
        var changes = new List<SyncChange>();
        var names = new HashSet<string>(destination.PathComparer);
        var blocked = new HashSet<string>(destination.PathComparer);
        foreach (var file in files.OrderBy(entry => entry.Path.Value, StringComparer.Ordinal))
        {
            if (!names.Add(file.Path.Value))
                throw new IOException($"Source paths collide at the destination: {file.Path}.");
            if (!file.Path.IsRoot && blocked.Contains(file.Path.Parent.Value))
            {
                if (file.IsDirectory) blocked.Add(file.Path.Value);
                changes.Add(new(file.Path, SyncKind.Conflict, "A parent path is blocked."));
                continue;
            }
            var target = await destination.GetInfoAsync(file.Path, cancellationToken).ConfigureAwait(false);
            if (target is null)
                changes.Add(new(file.Path, file.IsDirectory ? SyncKind.CreateDirectory : SyncKind.Copy));
            else if (target.IsDirectory != file.IsDirectory)
            {
                if (file.IsDirectory) blocked.Add(file.Path.Value);
                changes.Add(new(file.Path, SyncKind.Conflict, "File/directory mismatch."));
            }
            else if (!file.IsDirectory && (target.Length != file.Length ||
                await source.Sha256Async(file.Path, cancellationToken).ConfigureAwait(false) !=
                await destination.Sha256Async(file.Path, cancellationToken).ConfigureAwait(false)))
                changes.Add(new(file.Path, SyncKind.Conflict, "Destination has different content."));
        }
        return new(source, destination, changes.AsReadOnly());
    }

    public static async ValueTask ApplyAsync(SyncPlan plan, bool skipConflicts = false,
        CancellationToken cancellationToken = default)
    {
        if (!skipConflicts && plan.Changes.Any(change => change.Kind == SyncKind.Conflict))
            throw new IOException("Resolve synchronization conflicts before applying the plan.");
        foreach (var change in plan.Changes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (change.Kind == SyncKind.CreateDirectory)
                await plan.Destination.CreateDirectoryAsync(change.Path, cancellationToken).ConfigureAwait(false);
            else if (change.Kind == SyncKind.Copy)
                await plan.Source.TransferAsync(change.Path, plan.Destination, change.Path, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
        }
    }
}
