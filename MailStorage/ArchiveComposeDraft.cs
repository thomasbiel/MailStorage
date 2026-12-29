namespace MailStorage;

internal sealed record ArchiveComposeDraft(
    string To,
    string Subject,
    string Body,
    IReadOnlyList<ArchiveAttachment> Attachments,
    bool CanSend);
