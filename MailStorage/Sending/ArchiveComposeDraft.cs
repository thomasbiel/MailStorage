namespace MailStorage;

internal sealed record ArchiveComposeDraft(
    string To,
    string Cc,
    string Bcc,
    string Subject,
    string Body,
    IReadOnlyList<ArchiveAttachment> Attachments,
    bool CanSend);
