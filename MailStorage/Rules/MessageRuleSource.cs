namespace MailStorage;

internal sealed record MessageRuleSource(
    string Subject,
    IReadOnlyList<string> SenderAddresses,
    IReadOnlyList<string> RecipientAddresses,
    string Body);
