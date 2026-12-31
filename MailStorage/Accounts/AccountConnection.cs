using MailKit.Security;
using MimeKit;

namespace MailStorage;

internal sealed record AccountConnection(
    long? AccountId,
    string Pop3Host,
    int Pop3Port,
    SecureSocketOptions Pop3SocketOptions,
    string UserName,
    string? SmtpHost,
    int? SmtpPort,
    SecureSocketOptions? SmtpSocketOptions)
{
    public bool CanSend => !string.IsNullOrWhiteSpace(this.SmtpHost) && this.SmtpPort is > 0 &&
        this.SmtpSocketOptions is not null && !string.IsNullOrWhiteSpace(this.UserName) &&
        MailboxAddress.TryParse(this.UserName, out _);

    public Pop3CredentialKey CredentialKey => new(this.Pop3Host, this.Pop3Port, this.UserName);
}
