namespace MailStorage;

internal static class MailRuleMatcher
{
    public static IEnumerable<MailRule> Match(IEnumerable<MailRule> rules, long accountId, MailMetadata metadata)
    {
        return rules
            .Where(rule => rule.IsEnabled && (rule.AccountId is null || rule.AccountId == accountId) &&
                Matches(rule, metadata))
            .DistinctBy(rule => (rule.TargetFolderId, rule.MarkAsRead));
    }

    public static bool Matches(MailRule rule, MailMetadata metadata)
    {
        return Matches(
            rule,
            metadata.Subject,
            metadata.BodyText,
            metadata.SenderAddresses,
            metadata.RecipientAddresses);
    }

    public static bool MatchesStored(MailRule rule, MessageRuleSource source)
    {
        return Matches(
            rule,
            source.Subject,
            source.Body,
            source.SenderAddresses,
            source.RecipientAddresses);
    }

    private static bool Matches(
        MailRule rule,
        string subject,
        string body,
        IReadOnlyList<string> senders,
        IReadOnlyList<string> recipients)
    {
        var normalizedBody = rule.Conditions.Any(condition => condition.Field == RuleField.Body)
            ? body.ReplaceLineEndings("\n")
            : string.Empty;

        return rule.Conditions.Count > 0 && rule.Conditions.All(condition => condition.Field switch
        {
            RuleField.Sender => MatchesAddress(senders, condition),
            RuleField.Recipient => MatchesAddress(recipients, condition),
            RuleField.Subject => MatchesText(subject, condition),
            RuleField.Body => MatchesText(normalizedBody, condition),
            _ => false
        });
    }

    private static bool MatchesAddress(IReadOnlyList<string> addresses, RuleCondition condition)
    {
        if (condition.Operator != RuleOperator.AddressOrDomain) return false;

        var value = condition.Value.Trim();
        if (value.StartsWith('@'))
        {
            value = value[1..];
        }

        if (value.Contains('@'))
        {
            return addresses.Any(address => string.Equals(address, value, StringComparison.OrdinalIgnoreCase));
        }

        var domainSuffix = "@" + value;
        return addresses.Any(address => address.EndsWith(domainSuffix, StringComparison.OrdinalIgnoreCase));
    }

    private static bool MatchesText(string text, RuleCondition condition)
    {
        return condition.Operator switch
        {
            RuleOperator.Contains => text.Contains(condition.Value, StringComparison.OrdinalIgnoreCase),
            RuleOperator.StartsWith => text.StartsWith(condition.Value, StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }
}
