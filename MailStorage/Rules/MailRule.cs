namespace MailStorage;

internal sealed record MailRule(
    long Id,
    string Name,
    long? AccountId,
    long? TargetFolderId,
    string? TargetFolderName,
    bool IsEnabled,
    IReadOnlyList<RuleCondition> Conditions,
    bool MarkAsRead = false,
    FolderType? TargetFolderType = null);
