namespace MailStorage;

internal sealed record ValidatedFlagRule(
    string Name,
    long? AccountId,
    long? TargetFlagId,
    bool IsEnabled,
    IReadOnlyList<RuleCondition> Conditions,
    bool TargetTrash,
    bool MarkAsRead);
