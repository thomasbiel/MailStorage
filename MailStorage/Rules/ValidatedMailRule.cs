namespace MailStorage;

internal sealed record ValidatedMailRule(
    string Name,
    long? AccountId,
    long? TargetFolderId,
    bool IsEnabled,
    IReadOnlyList<RuleCondition> Conditions,
    bool MarkAsRead);
