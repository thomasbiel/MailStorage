namespace MailStorage;

internal sealed record ArchiveAccount(
    long Id,
    string DisplayName,
    string AccountType,
    string? LastFetchAt,
    string? LastFetchStatus);
