![Sunmeat.Portal logo](https://raw.githubusercontent.com/sunmeat/portal/main/docs/portal.png)

# Sunmeat.Portal

**Any file. Any storage. One gateway.**

A .NET API for local, temporary and in-memory storage. Stream files between roots, preview one-way synchronization, and verify backups with SHA-256.

[![NuGet](https://img.shields.io/nuget/v/Sunmeat.Portal?label=NuGet)](https://www.nuget.org/packages/Sunmeat.Portal/)
[![CI](https://github.com/sunmeat/portal/actions/workflows/ci.yml/badge.svg)](https://github.com/sunmeat/portal/actions/workflows/ci.yml)
[![MIT](https://img.shields.io/badge/license-MIT-blue)](https://github.com/sunmeat/portal/blob/main/LICENSE)
[![.NET](https://img.shields.io/badge/.NET-8%20%7C%209%20%7C%2010%20%7C%2011-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Support development](https://img.shields.io/badge/Support_development-EA4AAA?logo=githubsponsors&logoColor=white)](https://sunmeat.dev/support)

[Українська](https://github.com/sunmeat/portal/blob/main/README.uk.md)

## Install

The project targets .NET 8–11. Version **1.0.0** is available on NuGet.

```sh
dotnet add package Sunmeat.Portal --version 1.0.0
```

## Quick start

The example syncs a file, creates and verifies a backup, and restores it into a new storage.

```csharp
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
```

## Provider compatibility

| Storage | Read streams | No overwrite by default | Directories | Native move |
| --- | --- | --- | --- | --- |
| Local | Yes | Yes | Yes | Yes |
| Temporary | Yes | Yes | Yes | Yes |
| Memory | Yes | Yes | Yes | — |
| Read-only wrapper | Same as backing provider | — | Listing | — |
| HTTPS | Yes | — | — | — |

- `Portal.Local(root)`, `Portal.Temporary()`, and `Portal.Memory()` create independent stores. A temporary store cleans up its own directory on `DisposeAsync`.
- The caller owns streams returned by `OpenReadAsync`. `WriteAsync` reads from the current position and leaves the caller’s stream open. Use those APIs or `TransferAsync` for large files.
- Text and byte reads are buffered with a 16 MiB default limit. `WriteJsonAsync` and `ReadJsonAsync` take a `JsonTypeInfo<T>`.
- `SearchAsync` matches file suffixes, `Sha256Async` hashes streams, and `FindDuplicatesAsync` groups files by length and hash.
- `StorageSync.PreviewAsync` reads both stores. `ApplyAsync` copies missing files, creates directories, and reports conflicts. Use `skipConflicts: true` to copy the non-conflicting entries.
- `StorageBackup` publishes the manifest last. Restore checks bytes and destination conflicts. Set `overwrite: true` to replace an existing file.
- `MountTable` maps prefixes to named stores. Register `IPortalStorage` through your container’s factory for dependency injection.
- `Portal.Http(baseUri)` streams individual HTTPS files without following redirects. `LocalStorage.WatchAsync` provides local change notifications.

[Architecture, guarantees and limits](https://github.com/sunmeat/portal/blob/main/docs/architecture.md)
[Security policy](https://github.com/sunmeat/portal/blob/main/SECURITY.md)

### FTP and FTPS

Install `Sunmeat.Portal.Ftp` for FTP, explicit and implicit FTPS. The adapter uses a separate package and defaults to certificate-validated FTPS. See the [FTP provider guide](https://github.com/sunmeat/portal/blob/main/docs/ftp.md) for writable roots, usage, and protocol limits.

## Build

```sh
dotnet run --project examples/QuickStart -c Release
dotnet pack src/Sunmeat.Portal/Sunmeat.Portal.csproj -c Release -o artifacts
```

Run the local CLI from the repository with `dotnet run --project tools/Portal.Cli -- --help`. It supports listing, hashing, copying, sync previews, and backup creation, verification and restoration.

## Sunmeat ecosystem

Independent .NET libraries with a shared philosophy: simple APIs, modularity and open source.

| Library | Purpose | NuGet / Status |
| --- | --- | --- |
| [Sunmeat.Prism](https://github.com/sunmeat/prism) | Serialization and format conversion | [NuGet](https://www.nuget.org/packages/Sunmeat.Prism) |
| [Sunmeat.Pulse](https://github.com/sunmeat/pulse) | Structured logging | [NuGet](https://www.nuget.org/packages/Sunmeat.Pulse) |
| [Sunmeat.Nexus](https://github.com/sunmeat/nexus) | HTTP requests and API communication | [NuGet](https://www.nuget.org/packages/Sunmeat.Nexus) |
| [Sunmeat.Lens](https://github.com/sunmeat/lens) | Code analysis and architecture visualization | [NuGet](https://www.nuget.org/packages/Sunmeat.Lens) · [Roslyn](https://www.nuget.org/packages/Sunmeat.Lens.Roslyn) · [Raster](https://www.nuget.org/packages/Sunmeat.Lens.Raster) |
| [Sunmeat.Guard](https://github.com/sunmeat/guard) | Validation and argument checks | [NuGet](https://www.nuget.org/packages/Sunmeat.Guard) |
| [Sunmeat.Diff](https://github.com/sunmeat/diff) | Data comparison and patches | [NuGet](https://www.nuget.org/packages/Sunmeat.Diff) |
| [Sunmeat.Morph](https://github.com/sunmeat/morph) | Object mapping and transformation | [NuGet](https://www.nuget.org/packages/Sunmeat.Morph) |
| [Sunmeat.Forge](https://github.com/sunmeat/forge) | Synthetic data and test fixtures | [NuGet](https://www.nuget.org/packages/Sunmeat.Forge) |
| [Sunmeat.Signal](https://github.com/sunmeat/signal) | Multichannel notifications | [NuGet](https://www.nuget.org/packages/Sunmeat.Signal) · [Extensions.DependencyInjection](https://www.nuget.org/packages/Sunmeat.Signal.Extensions.DependencyInjection) |
| [Sunmeat.Vault](https://github.com/sunmeat/vault) | Cryptography and secret storage | [NuGet](https://www.nuget.org/packages/Sunmeat.Vault) |
| [Sunmeat.Portal](https://github.com/sunmeat/portal) **(this project)** | File systems, storage and backups | [NuGet](https://www.nuget.org/packages/Sunmeat.Portal/) |
| [Sunmeat.Scribe](https://github.com/sunmeat/scribe) | Document generation and processing | [NuGet 1.0.0](https://www.nuget.org/packages/Sunmeat.Scribe/1.0.0) |
| [Sunmeat.Flux](https://github.com/sunmeat/flux) | In-process Mediator, CQRS and Event Bus | [NuGet 1.0.0](https://www.nuget.org/packages/Sunmeat.Flux/) |
| [Sunmeat.Synapse](https://github.com/sunmeat/synapse) | Unified API for cloud and local AI models, routing and cost control | [NuGet 1.0.0](https://www.nuget.org/packages/Sunmeat.Synapse/) |

[All published packages](https://www.nuget.org/profiles/sunmeat) · [Ecosystem website](https://sunmeat.dev/dotnet)

---

## ❤️ Support the project

Sunmeat.Portal is free, open-source software created
and maintained by an independent developer.

If Portal saves you time, simplifies file management,
or helps you build reliable storage solutions,
consider supporting its continued development.

Building and maintaining free developer tools takes
time, effort, curiosity, and resources.

Your support helps fund:

- New storage providers and cloud integrations.
- Reliable file transfers and synchronization.
- Backup and recovery improvements.
- Security improvements and automated tests.
- Performance optimizations.
- Documentation and practical examples.
- Cloud infrastructure and storage testing costs.
- Long-term maintenance and platform compatibility.
- Development tools and AI-assisted development
  subscriptions, including ChatGPT.
- New open-source .NET libraries for the community.

Every contribution, regardless of its size,
makes a difference.

Even a small donation can help turn the next idea
into another free tool for developers.

If this library saved you an hour, consider helping
the developer create the next one.

[![Support development](https://img.shields.io/badge/Support_development-EA4AAA?style=for-the-badge&logo=githubsponsors&logoColor=white)](https://sunmeat.dev/support)
[![Patreon](https://img.shields.io/badge/Patreon-000000?style=for-the-badge&logo=patreon&logoColor=white)](https://www.patreon.com/sunmeat)
[![Monobank](https://img.shields.io/badge/Monobank-181717?style=for-the-badge&logoColor=white)](https://send.monobank.ua/2YRyvEGWAn)
[![Star on GitHub](https://img.shields.io/badge/Star_on_GitHub-181717?style=for-the-badge&logo=github&logoColor=white)](https://github.com/sunmeat/portal)
[![Developer website](https://img.shields.io/badge/sunmeat.dev-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)](https://sunmeat.dev/)


Financial support is entirely optional.
All library features remain free and open source.

External storage providers may charge separately
for their services.

You can also support the project by starring the
repository, reporting issues, contributing code,
or sharing Portal with other developers.


---

**Built with curiosity. Shared with the community.**

Copyright © 2026 Oleksandr Zahoruiko · [sunmeat.dev](https://sunmeat.dev/)
