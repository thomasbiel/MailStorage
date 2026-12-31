namespace MailStorage;

internal sealed class ArchiveListQuery
{
    public string? Folder { get; init; }
    public long? FolderId { get; init; }
    public string? SystemFolder { get; init; }
    public string? Search { get; init; }
    public string? Sort { get; init; }
    public string? Direction { get; init; }
    public int? Offset { get; init; }
    public int? Limit { get; init; }

    internal bool TryGetSystemFolderType(out FolderType? folderType)
    {
        folderType = null;
        if (this.SystemFolder is null) return true;

        if (!Enum.TryParse<FolderType>(this.SystemFolder, ignoreCase: true, out var parsed) ||
            parsed is not (FolderType.Inbox or FolderType.Sent or FolderType.Trash))
        {
            return false;
        }

        folderType = parsed;
        return true;
    }
}
