using MimeKit;

namespace MailStorage;

internal static class FlagRuleMatcher
{
    public static IEnumerable<FlagRule> Match(IEnumerable<FlagRule> rules, long accountId, MailMetadata metadata)
    {
        return rules
            .Where(rule => rule.IsEnabled && (rule.AccountId is null || rule.AccountId == accountId) &&
                Matches(rule, metadata))
            .DistinctBy(rule => (rule.TargetFlagId, rule.TargetTrash, rule.MarkAsRead));
    }

    public static bool Matches(FlagRule rule, MailMetadata metadata)
    {
        return Matches(
            rule,
            metadata.Subject,
            metadata.SenderAddresses,
            metadata.RecipientAddresses);
    }

    public static bool MatchesStored(FlagRule rule, string subject, string sender, string recipients)
    {
        var senders = rule.Conditions.Any(condition => condition.Field == RuleField.Sender) ? ReadAddresses(sender) : [];
        var recipientsList = rule.Conditions.Any(condition => condition.Field == RuleField.Recipient)
            ? ReadAddresses(recipients)
            : [];

        return Matches(rule, subject, senders, recipientsList);
    }

    private static string[] ReadAddresses(string value)
    {
        return InternetAddressList.TryParse(value, out var addresses)
            ? addresses.Mailboxes.Select(mailbox => mailbox.Address).ToArray()
            : [];
    }

    private static bool Matches(
        FlagRule rule,
        string subject,
        IReadOnlyList<string> senders,
        IReadOnlyList<string> recipients)
    {
        return rule.Conditions.Count > 0 && rule.Conditions.All(condition => condition.Field switch
        {
            RuleField.Sender => MatchesAddress(senders, condition),
            RuleField.Recipient => MatchesAddress(recipients, condition),
            RuleField.Subject => MatchesSubject(subject, condition),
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

    private static bool MatchesSubject(string subject, RuleCondition condition)
    {
        return condition.Operator switch
        {
            RuleOperator.Contains => subject.Contains(condition.Value, StringComparison.OrdinalIgnoreCase),
            RuleOperator.StartsWith => subject.StartsWith(condition.Value, StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }
}
