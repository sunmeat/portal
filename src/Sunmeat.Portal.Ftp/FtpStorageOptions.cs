namespace Sunmeat.Portal.Ftp;

public enum FtpTransport
{
    ExplicitTls,
    ImplicitTls,
    PlainFtp,
}

public enum FtpPassiveMode
{
    Extended,
    ClassicSameHost,
}

public sealed class FtpStorageOptions
{
    public required string Host { get; init; }
    public required string Username { get; init; }
    public required string Password { get; init; }
    public ushort? Port { get; init; }
    public StoragePath Root { get; init; }
    public FtpTransport Transport { get; init; } = FtpTransport.ExplicitTls;
    public FtpPassiveMode PassiveMode { get; init; } = FtpPassiveMode.Extended;
    public int MaxListingEntries { get; init; } = 10_000;
    /// <summary>Enable mutations in a root reserved for this writer. FTP lacks atomic no-clobber rename.</summary>
    public bool EnableWrites { get; init; }
}
