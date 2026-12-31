namespace MailStorage;

internal sealed record ArchiveMessageDetail(
    ArchiveMessage Message,
    string Recipients,
    string Body,
    string Folder,
    long FolderId,
    FolderType FolderType,
    IReadOnlyList<ArchiveAttachment> Attachments,
    bool AttachmentsPending)
{
    public bool FileTypeIconsAvailable { get; init; }
}
