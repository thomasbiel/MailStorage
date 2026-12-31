namespace MailStorage;

public sealed class EmailFetcherOptions
{
    public const string SectionName = "EmailFetcher";

    public bool Enabled { get; init; } = true;
}
