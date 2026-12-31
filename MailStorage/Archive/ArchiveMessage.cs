namespace MailStorage;

internal sealed record ArchiveMessage(
    long Id,
    string Subject,
    string Sender,
    string? ReceivedAt,
    bool IsRead,
    long? SizeBytes,
    bool HasAttachments);
