# Storage architecture

Portal uses a portable path type and an asynchronous storage interface over .NET streams.
Local and temporary storage use System.IO. The memory provider keeps a capacity-limited
in-memory tree. The read-only view exposes the backing read and listing capabilities.
These choices follow the strengths of System.IO and virtual file-system interfaces such
as Zio, while keeping provider APIs and dependencies outside the core.

## Data guarantees

Local writes stage bytes beside the final file, then rename on the same file system.
Cancellation and byte-limit errors before commit preserve the old file. New files use
non-overwriting placement unless the caller opts into replacement. This is not a
power-loss durability guarantee. Directory creation can leave empty parent directories
after an unsuccessful operation. Non-native moves copy successfully before deleting
the source. A failed deletion can leave both copies.

Configure local roots within directories controlled by the application. Do not allow
untrusted users or processes to rewrite directory entries, mount points, or hard links
concurrently. The application should also prevent nested or overlapping source and target
roots. Portable paths use forward slashes and exclude platform-reserved names. Listing
skips names Portal cannot represent and file-system links. Use an independent backup
process if those objects must be preserved.

The current one-way sync is additive. Preview does not write. Existing different files
and file/directory mismatches are reported as conflicts. Applying a plan never overwrites
or automatically removes files. A plan is not a snapshot of the source bytes.

A backup uses a unique snapshot directory and writes its manifest after the files.
Snapshots are not point-in-time across concurrent source changes. Use an idle source or
an external snapshot when consistency across files matters. Incomplete snapshots without
a manifest are not restorable. Restore preflights manifest and destinations, then stages
and verifies each file before committing it. An operational failure can leave a partially
restored tree of verified files. Use a new destination for whole-tree recovery or rely on
an external application-level transaction.

Metadata includes type, byte length, and modified time. Backups preserve file contents
and directory names, not ACLs, ownership, timestamps or platform-specific attributes.
The HTTPS provider reads individual files using GET and reports available metadata via HEAD.
It does not follow redirects, enumerate directory contents or write files. Hosts and paths
must be configured by the application.

Use `LocalStorage.WatchAsync` for best-effort change notifications on supported file systems.
Changes can be duplicated and overflow terminates the stream with an error. Rescan the
directory before resubscribing. Temporary staging paths are omitted.

FTP/FTPS, SFTP, cloud drivers, resumable transfers, mirroring, incremental backups,
and ecosystem-specific adapters are outside this build's API. An app can inject or mount
an independent implementation of `IPortalStorage`.

## Provider choices

| Project | License | Relevance to Portal |
| --- | --- | --- |
| [System.IO](https://learn.microsoft.com/dotnet/api/system.io) | [.NET runtime license](https://github.com/dotnet/runtime/blob/main/LICENSE.TXT) | Local streams, filesystem metadata and file change notifications. |
| [System.IO.Abstractions](https://github.com/TestableIO/System.IO.Abstractions) | MIT | A testable facade for the filesystem. Portal instead exposes an asynchronous storage interface and an in-memory provider that share the same contract. |
| [Zio](https://github.com/xoofx/zio) | BSD-2-Clause | Virtual filesystem design and path mapping. Portal keeps mounts explicit and leaves provider capabilities visible to callers. |
| [FluentFTP](https://github.com/robinrodricks/FluentFTP) | MIT | Candidate for an optional FTP/FTPS provider. Validate server TLS and separately test what rename and no-overwrite semantics each FTP server provides. |
| [SSH.NET](https://github.com/sshnet/SSH.NET) | MIT | Candidate for an optional SFTP provider with explicit server host-key verification. |
| [rclone](https://github.com/rclone/rclone) | MIT | Reference for cloud interoperability and preview-first synchronization. It runs as a separate command-line tool. |
| [AWS SDK for .NET](https://github.com/aws/aws-sdk-net) | Apache-2.0 | Candidate for S3. Test conditional writes, pagination and multipart cleanup on supported endpoints. |
| [Azure SDK for .NET](https://github.com/Azure/azure-sdk-for-net) | MIT | Candidate for Blob Storage. Blob prefixes and filesystem directories have different semantics. |
| [Google Cloud Client Libraries for .NET](https://github.com/googleapis/google-cloud-dotnet) | Apache-2.0 | Candidate for Google Cloud Storage. Generation preconditions can guard object replacement. |
| [SharpCompress](https://github.com/adamhathcock/sharpcompress) | MIT | Candidate for additional archive formats. Archive readers need entry-path validation and decompression limits. |

Portal's core uses the .NET base class library. The candidates in this table are for
independent optional providers and are not runtime dependencies of the core.
