namespace MailStorage;

internal sealed record ArchiveMessageDetail(
    ArchiveMessage Message,
    string Recipients,
    string Body,
    IReadOnlyList<string> Flags,
    bool IsTrashed,
    IReadOnlyList<ArchiveAttachment> Attachments,
    bool AttachmentsPending)
{
    public bool FileTypeIconsAvailable { get; init; }
}
