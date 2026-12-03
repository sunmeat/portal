# Security

Report suspected vulnerabilities privately through the project's GitHub security reporting
feature or email zahoruiko@sunmeat.dev. Include the package version, operating system,
affected API, and a reproduction with synthetic data.

Pass only application-owned directories to local storage. Portal validates relative paths
and rejects links below its root. BCL path-based checks cannot prevent another process
with write access to the same directory from racing a filesystem operation.

Treat backup manifests as untrusted data. Restore checks path structure, size and SHA-256.
For protection from an adversary who can replace both data and the manifest, authenticate
or sign the archive at the application level. Never commit credentials.
