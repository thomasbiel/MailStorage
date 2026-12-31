namespace MailStorage;

internal sealed record ArchiveAccount(
    long Id,
    string DisplayName,
    string AccountType,
    string? LastFetchAt,
    string? LastFetchStatus,
    string? Pop3Host = null,
    int? Pop3Port = null,
    string? Pop3SocketOptions = null,
    string? Pop3UserName = null,
    string? SmtpHost = null,
    int? SmtpPort = null,
    string? SmtpSocketOptions = null,
    int? Pop3RetentionMonths = null,
    int? Pop3PollIntervalMinutes = null)
{
    public Pop3ConnectionSettings GetPop3Settings()
    {
        return new Pop3ConnectionSettings
        {
            Host = this.Pop3Host!,
            Port = this.Pop3Port!.Value,
            SocketOptions = AccountSocketOptions.Parse(this.Pop3SocketOptions!),
            UserName = this.Pop3UserName!
        };
    }
}
