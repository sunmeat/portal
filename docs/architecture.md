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
