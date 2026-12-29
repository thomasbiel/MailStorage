namespace MailStorage;

internal sealed record FlagRuleInput(
    string? Name,
    long? AccountId,
    long? TargetFlagId,
    bool IsEnabled,
    IReadOnlyList<RuleConditionInput>? Conditions,
    bool TargetTrash = false,
    bool MarkAsRead = false);
