using Sunmeat.Portal;

await using var local = Portal.Temporary();
await using var archive = Portal.Temporary();
await using var workspace = Portal.Memory();

await local.WriteTextAsync("docs/hello.txt", "Hello, Portal!");
var plan = await StorageSync.PreviewAsync(local, workspace);
await StorageSync.ApplyAsync(plan);

var snapshot = await StorageBackup.CreateAsync(workspace, archive);
await StorageBackup.VerifyAsync(archive, snapshot);

await using var restored = Portal.Memory();
await StorageBackup.RestoreAsync(archive, snapshot, restored);
var text = await restored.ReadTextAsync("docs/hello.txt");
Console.WriteLine(text);
return text == "Hello, Portal!" ? 0 : 1;
