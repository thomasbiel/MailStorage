namespace MailStorage;

internal sealed record RuleConditionInput(RuleField Field, RuleOperator Operator, string? Value);
