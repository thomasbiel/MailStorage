namespace MailStorage;

internal static class MailRuleValidator
{
    private const int MaxNameLength = 255;
    private const int MaxValueLength = 500;
    private const int MaxConditions = 20;

    public static ValidatedMailRule? Validate(MailRuleInput? input)
    {
        if (input is null) return null;

        var name = input.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength || name.Any(char.IsControl))
        {
            return null;
        }

        var targetIsValid = input.TargetFolderId is null ? input.MarkAsRead : input.TargetFolderId > 0;
        if (!targetIsValid || input.Conditions is not { Count: > 0 and <= MaxConditions })
        {
            return null;
        }

        var conditions = new List<RuleCondition>(input.Conditions.Count);
        foreach (var condition in input.Conditions)
        {
            if (condition is null) return null;

            var value = condition.Field == RuleField.Body
                ? condition.Value?.ReplaceLineEndings("\n").Trim()
                : condition.Value?.Trim();

            if (string.IsNullOrEmpty(value) || value.Length > MaxValueLength ||
                value.Any(character => IsUnsupportedControl(character, condition.Field)) || !Enum.IsDefined(condition.Field) ||
                !Enum.IsDefined(condition.Operator) || !IsAllowed(condition.Field, condition.Operator))
            {
                return null;
            }

            if (condition.Field is RuleField.Sender or RuleField.Recipient && !IsValidAddressOrDomain(value))
            {
                return null;
            }

            conditions.Add(new RuleCondition(condition.Field, condition.Operator, value));
        }

        return new ValidatedMailRule(
            name,
            input.AccountId,
            input.TargetFolderId,
            input.IsEnabled,
            conditions,
            input.MarkAsRead);
    }

    private static bool IsAllowed(RuleField field, RuleOperator ruleOperator)
    {
        return field switch
        {
            RuleField.Sender or RuleField.Recipient => ruleOperator == RuleOperator.AddressOrDomain,
            RuleField.Subject or RuleField.Body => ruleOperator is RuleOperator.Contains or RuleOperator.StartsWith,
            _ => false
        };
    }

    private static bool IsUnsupportedControl(char character, RuleField field)
    {
        return char.IsControl(character) && (field != RuleField.Body || character is not ('\n' or '\t'));
    }

    private static bool IsValidAddressOrDomain(string value)
    {
        if (value.Any(char.IsWhiteSpace)) return false;

        if (value.StartsWith('@'))
        {
            return value.Length > 1 && value.IndexOf('@', 1) < 0;
        }

        var separator = value.IndexOf('@');
        return separator < 0
            ? value.Length > 0
            : separator > 0 && separator < value.Length - 1 && value.IndexOf('@', separator + 1) < 0;
    }
}
