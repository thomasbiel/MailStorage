using MailKit.Security;

namespace MailStorage;

internal sealed class Pop3ConnectionSettings
{
    private const int DefaultPop3TlsPort = 995;

    public string Host { get; init; } = string.Empty;

    public int Port { get; init; } = DefaultPop3TlsPort;

    public SecureSocketOptions SocketOptions { get; init; } = SecureSocketOptions.SslOnConnect;

    public string UserName { get; init; } = string.Empty;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(this.Host);

    public Pop3CredentialKey CredentialKey => new(this.Host, this.Port, this.UserName);
}
