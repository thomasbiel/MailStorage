namespace MailStorage;

internal sealed record ArchiveFlag(string Name, long Count, long UnreadCount, bool IsTrash = false, long? Id = null);
