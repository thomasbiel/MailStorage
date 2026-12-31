using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class MailRuleMatcherTests
{
    [Test]
    public void Matches_Exact_Sender_And_Domain_Recipients_Case_Insensitively()
    {
        var metadata = CreateMetadata(recipients: ["team@firma.de"]);
        var matching = CreateRule(
            1,
            10,
            new RuleCondition(RuleField.Sender, RuleOperator.AddressOrDomain, "CHEF@Example.COM"),
            new RuleCondition(RuleField.Recipient, RuleOperator.AddressOrDomain, "FIRMA.DE"));
        var partialMatch = CreateRule(
            2,
            20,
            new RuleCondition(RuleField.Sender, RuleOperator.AddressOrDomain, "@example.com"),
            new RuleCondition(RuleField.Subject, RuleOperator.Contains, "fehlt"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(MailRuleMatcher.Matches(matching, metadata), Is.True);
            Assert.That(MailRuleMatcher.Matches(partialMatch, metadata), Is.False);
            Assert.That(MailRuleMatcher.Matches(
                CreateRule(3, 30, new RuleCondition(RuleField.Recipient, RuleOperator.AddressOrDomain, "chef@example.com")),
                metadata), Is.False);
            Assert.That(MailRuleMatcher.Matches(
                CreateRule(4, 40, new RuleCondition(RuleField.Recipient, RuleOperator.AddressOrDomain, "TEAM@firma.de")),
                metadata), Is.True);
            Assert.That(MailRuleMatcher.Matches(
                CreateRule(5, 50, new RuleCondition(RuleField.Sender, RuleOperator.AddressOrDomain, "chef@example.com")),
                metadata), Is.True);
        }
    }

    [Test]
    public void Matches_Domain_Suffix_Only_On_Domain_Boundary()
    {
        var metadata = CreateMetadata(recipients: ["other@notfirma.de"]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(MailRuleMatcher.Matches(
                CreateRule(1, 10, new RuleCondition(RuleField.Recipient, RuleOperator.AddressOrDomain, "firma.de")),
                metadata), Is.False);
            Assert.That(MailRuleMatcher.Matches(
                CreateRule(2, 10, new RuleCondition(RuleField.Recipient, RuleOperator.AddressOrDomain, "@firma.de")),
                metadata), Is.False);
        }
    }

    [Test]
    public void Matches_Subject_Contains_And_StartsWith_Case_Insensitively()
    {
        var metadata = CreateMetadata(subject: "Rechnung März 2026");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(MailRuleMatcher.Matches(
                CreateRule(1, 10, new RuleCondition(RuleField.Subject, RuleOperator.Contains, "RECHNUNG")),
                metadata), Is.True);
            Assert.That(MailRuleMatcher.Matches(
                CreateRule(2, 10, new RuleCondition(RuleField.Subject, RuleOperator.StartsWith, "rechnung")),
                metadata), Is.True);
            Assert.That(MailRuleMatcher.Matches(
                CreateRule(3, 10, new RuleCondition(RuleField.Subject, RuleOperator.StartsWith, "März")),
                metadata), Is.False);
            Assert.That(MailRuleMatcher.Matches(
                CreateRule(4, 10, new RuleCondition(RuleField.Subject, RuleOperator.Contains, "April")),
                metadata), Is.False);
        }
    }

    [Test]
    public void Requires_All_Conditions_And_Rejects_Empty_Rules()
    {
        var metadata = CreateMetadata(subject: "Rechnung");
        var matching = CreateRule(
            1,
            10,
            new RuleCondition(RuleField.Subject, RuleOperator.Contains, "Rechnung"),
            new RuleCondition(RuleField.Sender, RuleOperator.AddressOrDomain, "example.com"));
        var failing = CreateRule(
            2,
            20,
            new RuleCondition(RuleField.Subject, RuleOperator.Contains, "Rechnung"),
            new RuleCondition(RuleField.Sender, RuleOperator.AddressOrDomain, "other.com"));
        var empty = CreateRule(3, 30);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(MailRuleMatcher.Matches(matching, metadata), Is.True);
            Assert.That(MailRuleMatcher.Matches(failing, metadata), Is.False);
            Assert.That(MailRuleMatcher.Matches(empty, metadata), Is.False);
        }
    }

    [Test]
    public void Combines_Matching_Rules_And_Respects_Account_Binding_And_Enabled_State()
    {
        var metadata = CreateMetadata(subject: "Rechnung");
        var condition = new RuleCondition(RuleField.Subject, RuleOperator.Contains, "Rechnung");
        var rules = new[]
        {
            CreateRule(1, 20, condition),
            CreateRule(2, 10, condition, accountId: 7),
            CreateRule(3, 30, condition, accountId: 8),
            CreateRule(4, 40, condition, accountId: null, isEnabled: false),
            CreateRule(5, 20, condition, accountId: 7)
        };

        Assert.That(MailRuleMatcher.Match(rules, 7, metadata).Select(rule => rule.TargetFolderId),
            Is.EquivalentTo(new[] { 10L, 20L }));
    }

    private static MailMetadata CreateMetadata(
        string subject = "Test",
        string sender = "chef@example.com",
        IReadOnlyList<string>? recipients = null)
    {
        var recipientAddresses = recipients ?? ["team@firma.de"];
        return new MailMetadata(
            null,
            subject,
            sender,
            string.Join(", ", recipientAddresses),
            null,
            null,
            "Text",
            [],
            [sender],
            recipientAddresses);
    }

    private static MailRule CreateRule(
        long id,
        long targetFolderId,
        params RuleCondition[] conditions)
    {
        return CreateRule(id, targetFolderId, conditions, accountId: null, isEnabled: true);
    }

    private static MailRule CreateRule(
        long id,
        long targetFolderId,
        RuleCondition condition,
        long? accountId,
        bool isEnabled = true)
    {
        return CreateRule(id, targetFolderId, [condition], accountId, isEnabled);
    }

    private static MailRule CreateRule(
        long id,
        long targetFolderId,
        IReadOnlyList<RuleCondition> conditions,
        long? accountId = null,
        bool isEnabled = true)
    {
        return new MailRule(id, $"Regel {id}", accountId, targetFolderId, "Ziel", isEnabled, conditions);
    }
}
