namespace MailStorage;

internal interface IPop3CredentialStore
{
    Task<string?> ReadAsync(Pop3CredentialKey key, CancellationToken cancellationToken);

    Task WriteAsync(Pop3CredentialKey key, string password, CancellationToken cancellationToken);
}
