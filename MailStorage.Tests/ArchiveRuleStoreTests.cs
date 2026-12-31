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
        var folders = new ArchiveFolderStore(database);
        using (var connection = database.OpenConnection())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "INSERT INTO accounts (id, display_name, account_type) VALUES (1, 'Privat', 'pop3');";
            command.ExecuteNonQuery();
        }

        var targetFolderId = folders.Create("Haus")!.Value;
        var rules = new ArchiveRuleStore(database);
        var input = new MailRuleInput(
            "  Haushalt  ",
            1,
            targetFolderId,
            true,
            [
                new RuleConditionInput(RuleField.Sender, RuleOperator.AddressOrDomain, " Chef@Example.com "),
                new RuleConditionInput(RuleField.Subject, RuleOperator.Contains, " Rechnung ")
            ]);

        var (createStatus, created) = rules.Create(input);
        Assert.That(createStatus, Is.EqualTo(MailRuleSaveStatus.Saved));
        Assert.That(created, Is.Not.Null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(created!.Name, Is.EqualTo("Haushalt"));
            Assert.That(created.AccountId, Is.EqualTo(1));
            Assert.That(created.TargetFolderId, Is.EqualTo(targetFolderId));
            Assert.That(created.TargetFolderName, Is.EqualTo("Haus"));
            Assert.That(created.IsEnabled, Is.True);
            Assert.That(created.Conditions.Select(condition => (condition.Field, condition.Operator, condition.Value)),
                Is.EqualTo(new[]
                {
                    (RuleField.Sender, RuleOperator.AddressOrDomain, "Chef@Example.com"),
                    (RuleField.Subject, RuleOperator.Contains, "Rechnung")
                }));
        }

        var updatedInput = new MailRuleInput(
            "Nur Betreff",
            null,
            targetFolderId,
            false,
            [new RuleConditionInput(RuleField.Subject, RuleOperator.StartsWith, "Mahnung")]);
        var (updateStatus, updated) = rules.Update(created.Id, updatedInput);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(updateStatus, Is.EqualTo(MailRuleSaveStatus.Saved));
            Assert.That(updated!.Name, Is.EqualTo("Nur Betreff"));
            Assert.That(updated.AccountId, Is.Null);
            Assert.That(updated.IsEnabled, Is.False);
            Assert.That(updated.Conditions.Single().Operator, Is.EqualTo(RuleOperator.StartsWith));
        }

        var reopened = new ArchiveRuleStore(new ArchiveDatabase(path));
        Assert.That(reopened.GetAll().Single().Conditions.Single().Value, Is.EqualTo("Mahnung"));
        Assert.That(rules.Update(999, updatedInput).Status, Is.EqualTo(MailRuleSaveStatus.NotFound));
        Assert.That(rules.Delete(created.Id), Is.True);
        Assert.That(rules.Delete(created.Id), Is.False);
        Assert.That(rules.GetAll(), Is.Empty);
    }

    [Test]
    public void Rejects_Invalid_Inputs_And_Unknown_References()
    {
        var database = this.CreateArchive();
        var folders = new ArchiveFolderStore(database);
        var targetFolderId = folders.Create("Haus")!.Value;
        var rules = new ArchiveRuleStore(database);
        var validCondition = new RuleConditionInput(RuleField.Subject, RuleOperator.Contains, "Test");
        var invalidInputs = new MailRuleInput[]
        {
            new(" ", null, targetFolderId, true, [validCondition]),
            new("Regel", null, targetFolderId, true, null),
            new("Regel", null, targetFolderId, true, []),
            new("Regel", null, 9999, true, [validCondition]),
            new("Regel", null, null, true, [validCondition]),
            new("Regel", null, 0, true, [validCondition], MarkAsRead: true),
            new("Regel", 9999, targetFolderId, true, [validCondition]),
            new("Regel", null, targetFolderId, true, [new RuleConditionInput(RuleField.Subject, RuleOperator.Contains, " ")]),
            new("Regel", null, targetFolderId, true,
                [new RuleConditionInput(RuleField.Sender, RuleOperator.Contains, "chef@example.com")]),
            new("Regel", null, targetFolderId, true,
                [new RuleConditionInput(RuleField.Subject, RuleOperator.AddressOrDomain, "Test")]),
            new("Regel", null, targetFolderId, true,
                [new RuleConditionInput(RuleField.Sender, RuleOperator.AddressOrDomain, "a b@example.com")])
        };

        using (Assert.EnterMultipleScope())
        {
            foreach (var input in invalidInputs)
            {
                var (status, rule) = rules.Create(input);
                Assert.That(status, Is.EqualTo(MailRuleSaveStatus.Invalid));
                Assert.That(rule, Is.Null);
            }

            Assert.That(rules.GetAll(), Is.Empty);
        }
    }

    [Test]
    public void Removes_Rules_When_Target_Folder_Is_Deleted_Or_Dissolved()
    {
        var database = this.CreateArchive();
        var folders = new ArchiveFolderStore(database);
        var hausId = folders.Create("Haus")!.Value;
        var offenId = folders.Create("Offen")!.Value;
        var zielId = folders.Create("Ziel")!.Value;
        var rules = new ArchiveRuleStore(database);
        var condition = new RuleConditionInput(RuleField.Subject, RuleOperator.Contains, "Test");
        var hausRule = rules.Create(new MailRuleInput("Haus-Regel", null, hausId, true, [condition])).Rule!;
        var offenRule = rules.Create(new MailRuleInput("Offen-Regel", null, offenId, true, [condition])).Rule!;

        Assert.That(folders.Delete(hausId), Is.True);
        Assert.That(rules.GetAll().Select(rule => rule.Id), Is.EqualTo(new[] { offenRule.Id }));
        Assert.That(folders.Dissolve(offenId, zielId), Is.True);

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
