namespace MailStorage;

internal sealed record MessageFolderMove(IReadOnlyList<long>? MessageIds, long FolderId);
