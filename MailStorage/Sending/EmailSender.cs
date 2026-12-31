using MailKit.Net.Smtp;
using Microsoft.Extensions.Options;
using MimeKit;

namespace MailStorage;

internal sealed class EmailSender
{
    private const int TimeoutMilliseconds = 30_000;
    private readonly ArchiveAccountStore? accounts;
    private readonly Pop3ConnectionSettings? account;
    private readonly EmailSenderOptions? options;
    private readonly IPop3CredentialStore credentialStore;

    internal EmailSender(ArchiveAccountStore accounts, IPop3CredentialStore credentialStore)
    {
        this.accounts = accounts;
        this.credentialStore = credentialStore;
    }

    internal EmailSender(
        Pop3ConnectionSettings account,
        IOptions<EmailSenderOptions> options,
        IPop3CredentialStore credentialStore)
    {
        this.account = account;
        this.options = options.Value;
        this.credentialStore = credentialStore;
    }

    public bool IsConfigured => this.ResolveConnection() is { CanSend: true };

    public async Task SendAsync(MimeMessage message, CancellationToken cancellationToken)
    {
        var connection = this.ResolveConnection();
        if (connection is not { CanSend: true })
        {
            throw new InvalidOperationException("Der Mailversand ist noch nicht eingerichtet.");
        }

        var password = await this.credentialStore.ReadAsync(connection.CredentialKey, cancellationToken);
        if (string.IsNullOrEmpty(password))
        {
            throw new InvalidOperationException("Im Betriebssystem-Tresor ist kein Passwort für das Mailkonto hinterlegt.");
        }

        message.From.Add(MailboxAddress.Parse(connection.UserName));
        using var client = new SmtpClient { Timeout = TimeoutMilliseconds };
        await client.ConnectAsync(
            connection.SmtpHost!,
            connection.SmtpPort!.Value,
            connection.SmtpSocketOptions!.Value,
            cancellationToken);

        await client.AuthenticateAsync(connection.UserName, password, cancellationToken);
        await client.SendAsync(FormatOptions.Default, new SmtpSendRequest(message), cancellationToken);
    }

    private AccountConnection? ResolveConnection()
    {
        if (this.accounts is not null)
        {
            var configured = this.accounts.GetOutgoingAccount();
            if (configured?.Pop3Host is null || configured.Pop3Port is null ||
                configured.Pop3SocketOptions is null || configured.Pop3UserName is null ||
                configured.SmtpHost is null || configured.SmtpPort is null ||
                configured.SmtpSocketOptions is null)
            {
                return null;
            }

            return new AccountConnection(
                configured.Id,
                configured.Pop3Host,
                configured.Pop3Port.Value,
                AccountSocketOptions.Parse(configured.Pop3SocketOptions),
                configured.Pop3UserName,
                configured.SmtpHost,
                configured.SmtpPort,
                AccountSocketOptions.Parse(configured.SmtpSocketOptions));
        }

        if (this.account is null || this.options is null || !this.account.IsConfigured ||
            string.IsNullOrWhiteSpace(this.options.Host))
        {
            return null;
        }

        return new AccountConnection(
            null,
            this.account.Host,
            this.account.Port,
            this.account.SocketOptions,
            this.account.UserName,
            this.options.Host,
            this.options.Port,
            this.options.SocketOptions);
    }
}
