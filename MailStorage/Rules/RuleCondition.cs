namespace MailStorage;

internal sealed record RuleCondition(RuleField Field, RuleOperator Operator, string Value);
