using MailKit.Security;

namespace MailStorage;

public sealed class EmailFetcherOptions
{
    public const string SectionName = "EmailFetcher";
    private const int DefaultPop3TlsPort = 995;
    private const string DefaultStoragePath = "MailArchive";

    public string Host { get; init; } = string.Empty;
    public int Port { get; init; } = DefaultPop3TlsPort;
    public SecureSocketOptions SocketOptions { get; init; } = SecureSocketOptions.SslOnConnect;
    public string UserName { get; init; } = string.Empty;
    public string Password { get; init; } = string.Empty;
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMinutes(15);
    public string StoragePath { get; init; } = DefaultStoragePath;
}
