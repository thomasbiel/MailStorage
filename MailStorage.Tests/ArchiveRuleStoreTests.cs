using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class ArchiveRuleStoreTests
{
    private DirectoryInfo directory = null!;

    [SetUp]
    public void Create_Test_Directory()
    {
        this.directory = Directory.CreateTempSubdirectory("mailstorage-rules-");
    }

    [TearDown]
    public void Remove_Test_Directory()
    {
        foreach (var file in this.directory.EnumerateFiles())
        {
            file.Delete();
        }

        this.directory.Delete();
    }

    [Test]
    public void Creates_Updates_And_Persists_Rules_With_Conditions()
    {
        var path = Path.Combine(this.directory.FullName, "archive.sqlite");
        var database = new ArchiveDatabase(path);
        var flags = new ArchiveFlagStore(database);
        using (var connection = database.OpenConnection())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "INSERT INTO accounts (id, display_name, account_type) VALUES (1, 'Privat', 'pop3');";
            command.ExecuteNonQuery();
        }

        var targetFlagId = flags.Create("Haus")!.Value;
        var rules = new ArchiveRuleStore(database);
        var input = new FlagRuleInput(
            "  Haushalt  ",
            1,
            targetFlagId,
            true,
            [
                new RuleConditionInput(RuleField.Sender, RuleOperator.AddressOrDomain, " Chef@Example.com "),
                new RuleConditionInput(RuleField.Subject, RuleOperator.Contains, " Rechnung ")
            ]);

        var (createStatus, created) = rules.Create(input);
        Assert.That(createStatus, Is.EqualTo(FlagRuleSaveStatus.Saved));
        Assert.That(created, Is.Not.Null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(created!.Name, Is.EqualTo("Haushalt"));
            Assert.That(created.AccountId, Is.EqualTo(1));
            Assert.That(created.TargetFlagId, Is.EqualTo(targetFlagId));
            Assert.That(created.TargetFlagName, Is.EqualTo("Haus"));
            Assert.That(created.IsEnabled, Is.True);
            Assert.That(created.Conditions.Select(condition => (condition.Field, condition.Operator, condition.Value)),
                Is.EqualTo(new[]
                {
                    (RuleField.Sender, RuleOperator.AddressOrDomain, "Chef@Example.com"),
                    (RuleField.Subject, RuleOperator.Contains, "Rechnung")
                }));
        }

        var updatedInput = new FlagRuleInput(
            "Nur Betreff",
            null,
            targetFlagId,
            false,
            [new RuleConditionInput(RuleField.Subject, RuleOperator.StartsWith, "Mahnung")]);
        var (updateStatus, updated) = rules.Update(created.Id, updatedInput);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(updateStatus, Is.EqualTo(FlagRuleSaveStatus.Saved));
            Assert.That(updated!.Name, Is.EqualTo("Nur Betreff"));
            Assert.That(updated.AccountId, Is.Null);
            Assert.That(updated.IsEnabled, Is.False);
            Assert.That(updated.Conditions.Single().Operator, Is.EqualTo(RuleOperator.StartsWith));
        }

        var reopened = new ArchiveRuleStore(new ArchiveDatabase(path));
        Assert.That(reopened.GetAll().Single().Conditions.Single().Value, Is.EqualTo("Mahnung"));
        Assert.That(rules.Update(999, updatedInput).Status, Is.EqualTo(FlagRuleSaveStatus.NotFound));
        Assert.That(rules.Delete(created.Id), Is.True);
        Assert.That(rules.Delete(created.Id), Is.False);
        Assert.That(rules.GetAll(), Is.Empty);
    }

    [Test]
    public void Rejects_Invalid_Inputs_And_Unknown_References()
    {
        var database = this.CreateArchive();
        var flags = new ArchiveFlagStore(database);
        var targetFlagId = flags.Create("Haus")!.Value;
        var inboxId = new ArchiveQueries(database).GetFlags().Single(flag => flag.Name == ArchiveFlagName.Inbox).Id!.Value;
        var rules = new ArchiveRuleStore(database);
        var validCondition = new RuleConditionInput(RuleField.Subject, RuleOperator.Contains, "Test");
        var invalidInputs = new FlagRuleInput[]
        {
            new(" ", null, targetFlagId, true, [validCondition]),
            new("Regel", null, targetFlagId, true, null),
            new("Regel", null, targetFlagId, true, []),
            new("Regel", null, 9999, true, [validCondition]),
            new("Regel", null, null, true, [validCondition]),
            new("Regel", null, targetFlagId, true, [validCondition], TargetTrash: true),
            new("Regel", null, inboxId, true, [validCondition]),
            new("Regel", 9999, targetFlagId, true, [validCondition]),
            new("Regel", null, targetFlagId, true, [new RuleConditionInput(RuleField.Subject, RuleOperator.Contains, " ")]),
            new("Regel", null, targetFlagId, true,
                [new RuleConditionInput(RuleField.Sender, RuleOperator.Contains, "chef@example.com")]),
            new("Regel", null, targetFlagId, true,
                [new RuleConditionInput(RuleField.Subject, RuleOperator.AddressOrDomain, "Test")]),
            new("Regel", null, targetFlagId, true,
                [new RuleConditionInput(RuleField.Sender, RuleOperator.AddressOrDomain, "a b@example.com")])
        };

        using (Assert.EnterMultipleScope())
        {
            foreach (var input in invalidInputs)
            {
                var (status, rule) = rules.Create(input);
                Assert.That(status, Is.EqualTo(FlagRuleSaveStatus.Invalid));
                Assert.That(rule, Is.Null);
            }

            Assert.That(rules.GetAll(), Is.Empty);
        }
    }

    [Test]
    public void Removes_Rules_When_Target_Flag_Is_Deleted_Or_Dissolved()
    {
        var database = this.CreateArchive();
        var flags = new ArchiveFlagStore(database);
        var hausId = flags.Create("Haus")!.Value;
        var offenId = flags.Create("Offen")!.Value;
        var zielId = flags.Create("Ziel")!.Value;
        var rules = new ArchiveRuleStore(database);
        var condition = new RuleConditionInput(RuleField.Subject, RuleOperator.Contains, "Test");
        var hausRule = rules.Create(new FlagRuleInput("Haus-Regel", null, hausId, true, [condition])).Rule!;
        var offenRule = rules.Create(new FlagRuleInput("Offen-Regel", null, offenId, true, [condition])).Rule!;

        Assert.That(flags.Delete(hausId), Is.True);
        Assert.That(rules.GetAll().Select(rule => rule.Id), Is.EqualTo(new[] { offenRule.Id }));
        Assert.That(flags.Dissolve(offenId, zielId), Is.True);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(rules.GetAll(), Is.Empty);
            Assert.That(rules.Delete(hausRule.Id), Is.False);
        }
    }

    private ArchiveDatabase CreateArchive()
    {
        var database = new ArchiveDatabase(Path.Combine(this.directory.FullName, "archive.sqlite"));
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO accounts (id, display_name, account_type) VALUES (1, 'Privat', 'pop3');";
        command.ExecuteNonQuery();
        return database;
    }
}
