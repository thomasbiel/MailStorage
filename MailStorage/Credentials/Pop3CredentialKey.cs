namespace MailStorage;

internal sealed record Pop3CredentialKey(string Host, int Port, string UserName)
{
    public string Service => $"MailStorage/POP3/{this.Host.ToLowerInvariant()}:{this.Port}";
    public string Target => $"{this.Service}/{this.UserName}";
}
