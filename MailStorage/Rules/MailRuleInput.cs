namespace MailStorage;

internal sealed record MailRuleInput(
    string? Name,
    long? AccountId,
    long? TargetFolderId,
    bool IsEnabled,
    IReadOnlyList<RuleConditionInput>? Conditions,
    bool MarkAsRead = false);
