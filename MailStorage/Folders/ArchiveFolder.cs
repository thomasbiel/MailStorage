namespace MailStorage;

internal sealed record ArchiveFolder(
    long Id,
    string Name,
    long Count,
    long UnreadCount,
    FolderType Type = FolderType.Custom,
    int? RetentionDays = null);
