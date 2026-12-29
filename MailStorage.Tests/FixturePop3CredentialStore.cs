namespace MailStorage.Tests;

internal sealed class FixturePop3CredentialStore : IPop3CredentialStore
{
    public Task<string?> ReadAsync(Pop3CredentialKey key, CancellationToken cancellationToken)
    {
        return Task.FromResult<string?>("fixture-password");
    }

    public Task WriteAsync(Pop3CredentialKey key, string password, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }
}
