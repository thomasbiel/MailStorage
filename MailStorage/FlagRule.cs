namespace MailStorage;

internal sealed record FlagRule(
    long Id,
    string Name,
    long? AccountId,
    long? TargetFlagId,
    string? TargetFlagName,
    bool IsEnabled,
    IReadOnlyList<RuleCondition> Conditions,
    bool TargetTrash = false,
    bool MarkAsRead = false);
