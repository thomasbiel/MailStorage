using MailKit.Net.Smtp;
using Microsoft.Extensions.Options;
using MimeKit;

namespace MailStorage;

internal sealed class EmailSender(
    IOptions<EmailFetcherOptions> account,
    IOptions<EmailSenderOptions> options,
    IPop3CredentialStore credentialStore)
{
    private const int TimeoutMilliseconds = 30_000;
    private readonly EmailFetcherOptions account = account.Value;
    private readonly EmailSenderOptions options = options.Value;
    private readonly IPop3CredentialStore credentialStore = credentialStore;

    public bool IsConfigured => this.account.IsConfigured && !string.IsNullOrWhiteSpace(this.options.Host)
        && MailboxAddress.TryParse(this.account.UserName, out _);

    public async Task SendAsync(MimeMessage message, CancellationToken cancellationToken)
    {
        if (!this.IsConfigured) throw new InvalidOperationException("Der Mailversand ist noch nicht eingerichtet.");

        var password = await this.credentialStore.ReadAsync(this.account.CredentialKey, cancellationToken);
        if (string.IsNullOrEmpty(password))
        {
            throw new InvalidOperationException("Im Betriebssystem-Tresor ist kein Passwort für das Mailkonto hinterlegt.");
        }

        message.From.Add(MailboxAddress.Parse(this.account.UserName));
        using var client = new SmtpClient { Timeout = TimeoutMilliseconds };
        await client.ConnectAsync(
            this.options.Host,
            this.options.Port,
            this.options.SocketOptions,
            cancellationToken);

        await client.AuthenticateAsync(this.account.UserName, password, cancellationToken);
        await client.SendAsync(FormatOptions.Default, new SmtpSendRequest(message), cancellationToken);
    }
}
