using MailKit.Net.Pop3;
using MailKit.Security;

namespace MailStorage;

internal sealed class Pop3Connection(IPop3CredentialStore credentialStore)
{
    private const int TimeoutMilliseconds = 30_000;
    private readonly IPop3CredentialStore credentialStore = credentialStore;

    public async Task<Pop3Client> OpenAsync(EmailFetcherOptions settings, CancellationToken cancellationToken)
    {
        var password = await this.credentialStore.ReadAsync(settings.CredentialKey, cancellationToken);
        if (string.IsNullOrEmpty(password))
        {
            throw new InvalidOperationException("Im Betriebssystem-Tresor ist noch kein POP3-Passwort hinterlegt.");
        }

        var client = new Pop3Client { Timeout = TimeoutMilliseconds };
        try
        {
            await client.ConnectAsync(
                settings.Host,
                settings.Port,
                settings.SocketOptions,
                cancellationToken);

            try
            {
                await client.AuthenticateAsync(settings.UserName, password, cancellationToken);
            }
            catch (AuthenticationException)
            {
                throw new InvalidOperationException("Der POP3-Server hat die Anmeldung abgelehnt.");
            }

            return client;
        }
        catch
        {
            await client.DisposeAsync();
            throw;
        }
    }
}
