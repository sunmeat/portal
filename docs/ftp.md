# Sunmeat.Portal.Ftp

Optional FTP and FTPS storage for Sunmeat.Portal 1.0.0, using
[FluentFTP](https://github.com/robinrodricks/FluentFTP) (MIT).

After publication, install it with:

```sh
dotnet add package Sunmeat.Portal.Ftp --version 1.0.0
```

The connection defaults to explicit FTPS on port 21. The usual implicit FTPS
port is 990. FTPS validates the certificate chain and host name using the system
trust store, uses TLS 1.2 or 1.3, and encrypts data connections. Select
`FtpTransport.PlainFtp` explicitly for a legacy server on a trusted network,
since plain FTP sends credentials and data without encryption.

```csharp
using Sunmeat.Portal;
using Sunmeat.Portal.Ftp;

await using var remote = await FtpStorage.ConnectAsync(new FtpStorageOptions
{
    Host = "ftp.example.com",
    Username = Environment.GetEnvironmentVariable("PORTAL_FTP_USER")!,
    Password = Environment.GetEnvironmentVariable("PORTAL_FTP_PASSWORD")!,
    Root = "portal",
    EnableWrites = true,
});

await remote.WriteTextAsync("reports/example.txt", "Hello, Portal!");
Console.WriteLine(await remote.ReadTextAsync("reports/example.txt"));
```

- Use a dedicated, server-confined account and a pre-existing root. With
  `EnableWrites` enabled, reserve that root for this writer. Portal serializes
  control operations on each storage instance. Other clients or processes can
  race FTP's destination check and rename because FTP has no portable
  atomic no-overwrite operation. Coordinate writes before enabling them.
- Downloads stream from a separate connection that closes with the returned
  stream. Uploads stage the caller's stream in a private local temporary file,
  report transferred bytes during the FTP upload, and check the staged remote
  size before renaming it. A failed cleanup can leave a reserved
  `.portal-stage-*` file for the server operator.
- File paths are relative to the FTP root. Use the exact case returned in a
  listing. The provider rejects case collisions and skips links the server
  identifies. Server account confinement also covers links and aliases that
  the server does not report.
- Recursive listing, metadata, directory creation, file deletion and native
  file rename are supported. Directory deletion uses non-recursive RMD.
  An explicit overwrite uses the server's RNTO behavior and fails if the
  server refuses replacement. Portal never deletes the destination to force
  a rename. The server must support SIZE for verified uploads.
- EPSV is the default. Use `FtpPassiveMode.ClassicSameHost` for a legacy IPv4
  server that requires PASV. Its advertised address is ignored in favor of
  the control server's address. FTP active mode and SFTP are outside this adapter.

[Portal source and documentation](https://github.com/sunmeat/portal)
