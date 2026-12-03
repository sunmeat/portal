using Sunmeat.Portal;

const string help = """
Portal CLI
  list <root>
  hash <root> <file>
  copy <source-root> <file> <destination-root> <target>
  sync-preview <source-root> <destination-root>
  backup <source-root> <backup-root>
  verify <backup-root> <snapshot-guid>
  restore <backup-root> <snapshot-guid> <destination-root>
""";
if (args is [] or ["--help"] or ["-h"])
{
    Console.WriteLine(help);
    return 0;
}

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, signal) =>
{
    signal.Cancel = true;
    cancellation.Cancel();
};
var token = cancellation.Token;

try
{
    switch (args)
    {
        case ["list", var root]:
            await using (var storage = OpenExisting(root))
                await foreach (var entry in storage.ListAsync(default, new(Recursive: true), token))
                    Console.WriteLine($"{(entry.IsDirectory ? "dir" : "file")}\t{entry.Length}\t{entry.Path}");
            break;
        case ["hash", var root, var file]:
            await using (var storage = OpenExisting(root))
                Console.WriteLine(await storage.Sha256Async(file, token));
            break;
        case ["copy", var from, var file, var to, var target]:
            await using (var source = OpenExisting(from))
            await using (var destination = Portal.Local(to))
                await source.TransferAsync(file, destination, target, cancellationToken: token);
            break;
        case ["sync-preview", var from, var to]:
            // Opening a nonexistent LocalStorage creates a directory, so require both here.
            await using (var source = OpenExisting(from))
            await using (var destination = OpenExisting(to))
            {
                var plan = await StorageSync.PreviewAsync(source, destination, cancellationToken: token);
                foreach (var change in plan.Changes)
                    Console.WriteLine($"{change.Kind}\t{change.Path}\t{change.Reason}");
            }
            break;
        case ["backup", var from, var to]:
            await using (var source = OpenExisting(from))
            await using (var archive = Portal.Local(to))
                Console.WriteLine(await StorageBackup.CreateAsync(source, archive, token));
            break;
        case ["verify", var root, var id] when Guid.TryParse(id, out var snapshot):
            await using (var archive = OpenExisting(root))
                Console.WriteLine($"Verified {(await StorageBackup.VerifyAsync(archive, snapshot, token)).Entries.Count} entries.");
            break;
        case ["restore", var root, var id, var to] when Guid.TryParse(id, out var snapshot):
            await using (var archive = OpenExisting(root))
            await using (var destination = Portal.Local(to))
                await StorageBackup.RestoreAsync(archive, snapshot, destination, cancellationToken: token);
            break;
        default:
            Console.Error.WriteLine(help);
            return 2;
    }
    return 0;
}
catch (OperationCanceledException) when (token.IsCancellationRequested)
{
    return 130;
}
catch (Exception exception) when (exception is IOException or ArgumentException or
    UnauthorizedAccessException or System.Text.Json.JsonException)
{
    Console.Error.WriteLine(exception.Message);
    return 1;
}

static LocalStorage OpenExisting(string path)
{
    if (!Directory.Exists(path)) throw new DirectoryNotFoundException(path);
    return Portal.Local(path);
}
