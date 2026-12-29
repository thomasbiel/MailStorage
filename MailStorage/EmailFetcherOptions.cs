using MailKit.Security;

namespace MailStorage;

public sealed class EmailFetcherOptions
{
    public const string SectionName = "EmailFetcher";
    private const int DefaultPop3TlsPort = 995;
    private const string DefaultStoragePath = "MailArchive";

    public bool Enabled { get; init; } = true;
    public string Host { get; init; } = string.Empty;
    public int Port { get; init; } = DefaultPop3TlsPort;
    public SecureSocketOptions SocketOptions { get; init; } = SecureSocketOptions.SslOnConnect;
    public string UserName { get; init; } = string.Empty;
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMinutes(15);
    public string StoragePath { get; init; } = DefaultStoragePath;
    internal bool IsConfigured => !string.IsNullOrWhiteSpace(this.Host);
    internal Pop3CredentialKey CredentialKey => new(this.Host, this.Port, this.UserName);

    public string ResolveStoragePath(string contentRootPath)
    {
        return Path.IsPathFullyQualified(this.StoragePath)
            ? this.StoragePath
            : Path.GetFullPath(this.StoragePath, contentRootPath);
    }
}
