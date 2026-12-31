namespace MailStorage;

internal sealed record ArchiveComposeInput(
    string? To,
    string? Cc,
    string? Bcc,
    string? Subject,
    string? Body,
    IReadOnlyList<ComposeAttachmentInput>? Attachments);
