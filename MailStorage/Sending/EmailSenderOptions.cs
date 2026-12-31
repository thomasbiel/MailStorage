using MailKit.Security;

namespace MailStorage;

internal sealed class EmailSenderOptions
{
    public const string SectionName = "EmailSender";
    private const int DefaultSubmissionPort = 587;

    public string Host { get; init; } = string.Empty;
    public int Port { get; init; } = DefaultSubmissionPort;
    public SecureSocketOptions SocketOptions { get; init; } = SecureSocketOptions.StartTls;
}
