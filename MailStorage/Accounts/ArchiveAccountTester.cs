using MailKit.Net.Smtp;

namespace MailStorage;

internal sealed class ArchiveAccountTester(
    ArchiveAccountStore accounts,
    IPop3CredentialStore credentialStore,
    Pop3Connection connection)
{
    private const int SmtpTimeoutMilliseconds = 30_000;

    public async Task<AccountTestResult?> TestAsync(long id, CancellationToken cancellationToken)
    {
        var account = accounts.GetAccount(id);
        if (account is null) return null;

        var pop3 = await this.TestPop3Async(account, cancellationToken);
        if (pop3.Status == AccountTestStatus.Ok)
        {
            accounts.ClearFetchStatus(id);
        }

        var smtp = await this.TestSmtpAsync(account, cancellationToken);
        return new AccountTestResult(pop3, smtp);
    }

    private async Task<AccountTestCheck> TestPop3Async(ArchiveAccount account, CancellationToken cancellationToken)
    {
        if (account.AccountType != "pop3" || account.Pop3Host is null || account.Pop3Port is null ||
            account.Pop3SocketOptions is null || account.Pop3UserName is null)
        {
            return new AccountTestCheck(AccountTestStatus.NotConfigured, "POP3 ist nicht konfiguriert.");
        }

        try
        {
            await using var client = await connection.OpenAsync(account.GetPop3Settings(), cancellationToken);
            await client.DisconnectAsync(quit: true, cancellationToken);
            return new AccountTestCheck(AccountTestStatus.Ok, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return new AccountTestCheck(AccountTestStatus.Failed, exception.Message);
        }
    }

    private async Task<AccountTestCheck> TestSmtpAsync(ArchiveAccount account, CancellationToken cancellationToken)
    {
        if (account.AccountType != "pop3" || account.SmtpHost is null || account.SmtpPort is null ||
            account.SmtpSocketOptions is null || account.Pop3Host is null || account.Pop3Port is null ||
            account.Pop3UserName is null)
        {
            return new AccountTestCheck(AccountTestStatus.NotConfigured, "SMTP ist nicht konfiguriert.");
        }

        var password = await credentialStore.ReadAsync(
            new Pop3CredentialKey(account.Pop3Host, account.Pop3Port.Value, account.Pop3UserName),
            cancellationToken);
        if (string.IsNullOrEmpty(password))
        {
            return new AccountTestCheck(
                AccountTestStatus.Failed,
                "Im Betriebssystem-Tresor ist kein Passwort für das Mailkonto hinterlegt.");
        }

        using var client = new SmtpClient { Timeout = SmtpTimeoutMilliseconds };
        try
        {
            await client.ConnectAsync(
                account.SmtpHost,
                account.SmtpPort.Value,
                AccountSocketOptions.Parse(account.SmtpSocketOptions),
                cancellationToken);
            await client.AuthenticateAsync(account.Pop3UserName, password, cancellationToken);
            await client.DisconnectAsync(quit: true, cancellationToken);
            return new AccountTestCheck(AccountTestStatus.Ok, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return new AccountTestCheck(AccountTestStatus.Failed, exception.Message);
        }
    }
}
