using System.Text;
using MimeKit;
using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class Pop3RuleApplicationTests
{
    private DirectoryInfo directory = null!;

    [SetUp]
    public void Create_Test_Directory()
    {
        this.directory = Directory.CreateTempSubdirectory("mailstorage-pop3-rules-");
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
    public void Applies_All_Matching_Rules_When_Archiving_New_Pop3_Mail()
    {
        var database = this.CreateArchive();
        var flags = new ArchiveFlagStore(database);
        var hausId = flags.Create("Haus")!.Value;
        var chefId = flags.Create("Chef")!.Value;
        var offenId = flags.Create("Offen")!.Value;
        using var connection = database.OpenConnection();
        var writer = new Pop3ArchiveWriter(connection, "key", "Privat");
        var rules = new ArchiveRuleStore(database);
        rules.Create(new FlagRuleInput(
            "Chef-Domain",
            null,
            hausId,
            true,
            [new RuleConditionInput(RuleField.Sender, RuleOperator.AddressOrDomain, "example.com")]));
        rules.Create(new FlagRuleInput(
            "Rechnung",
            1,
            chefId,
            true,
            [new RuleConditionInput(RuleField.Subject, RuleOperator.StartsWith, "Rechnung")]));
        rules.Create(new FlagRuleInput(
            "Deaktiviert",
            null,
            offenId,
            false,
            [new RuleConditionInput(RuleField.Subject, RuleOperator.Contains, "Rechnung")]));

        var saved = writer.SaveMessage(
            CreateMime("Rechnung März", "Chef <chef@example.com>", "Team <team@firma.de>"),
            "uid-1",
            DateTimeOffset.UtcNow,
            CancellationToken.None);

        var message = new ArchiveQueries(database).ListMessages(new ArchiveListQuery()).Messages.Single();
        var detail = new ArchiveQueries(database).GetMessage(message.Id)!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved, Is.True);
            Assert.That(detail.Flags, Is.EquivalentTo(new[] { "Haus", "Chef" }));
        }
    }

    [Test]
    public void Ignores_Other_Account_Rules_And_Keeps_Flags_When_Rules_Change_Later()
    {
        var database = this.CreateArchive();
        var flags = new ArchiveFlagStore(database);
        var hausId = flags.Create("Haus")!.Value;
        var chefId = flags.Create("Chef")!.Value;
        using var connection = database.OpenConnection();
        var first = new Pop3ArchiveWriter(connection, "key-1", "Erstes Konto");
        var second = new Pop3ArchiveWriter(connection, "key-2", "Zweites Konto");
        var rules = new ArchiveRuleStore(database);
        var (_, firstAccountRule) = rules.Create(new FlagRuleInput(
            "Chef",
            1,
            chefId,
            true,
            [new RuleConditionInput(RuleField.Sender, RuleOperator.AddressOrDomain, "chef@example.com")]));
        rules.Create(new FlagRuleInput(
            "Deaktiviert",
            null,
            hausId,
            false,
            [new RuleConditionInput(RuleField.Subject, RuleOperator.Contains, "Rechnung")]));

        var mime = CreateMime("Rechnung März", "Chef <chef@example.com>", "Team <team@firma.de>");
        second.SaveMessage(mime, "uid-1", DateTimeOffset.UtcNow, CancellationToken.None);
        first.SaveMessage(mime, "uid-1", DateTimeOffset.UtcNow, CancellationToken.None);

        var archive = new ArchiveQueries(database);
        var firstAccount = archive.GetAccounts().Single(account => account.DisplayName == "Erstes Konto");
        var secondAccount = archive.GetAccounts().Single(account => account.DisplayName == "Zweites Konto");
        var firstDetail = archive.ListMessages(new ArchiveListQuery()).Messages
            .Select(message => archive.GetMessage(message.Id)!)
            .Single(detail => GetAccountId(database, detail.Message.Id) == firstAccount.Id);
        var secondDetail = archive.ListMessages(new ArchiveListQuery()).Messages
            .Select(message => archive.GetMessage(message.Id)!)
            .Single(detail => GetAccountId(database, detail.Message.Id) == secondAccount.Id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(firstDetail.Flags, Is.EqualTo(new[] { "Chef" }));
            Assert.That(secondDetail.Flags, Is.Empty);
        }

        Assert.That(rules.Delete(firstAccountRule!.Id), Is.True);
        first.SaveMessage(
            CreateMime("Rechnung April", "Chef <chef@example.com>", "Team <team@firma.de>"),
            "uid-2",
            DateTimeOffset.UtcNow,
            CancellationToken.None);

        var allDetails = archive.ListMessages(new ArchiveListQuery()).Messages
            .Select(message => archive.GetMessage(message.Id)!)
            .ToArray();
        var oldDetail = allDetails.Single(detail => detail.Message.Subject == "Rechnung März" &&
            GetAccountId(database, detail.Message.Id) == firstAccount.Id);
        var newDetail = allDetails.Single(detail => detail.Message.Subject == "Rechnung April");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(oldDetail.Flags, Is.EqualTo(new[] { "Chef" }));
            Assert.That(newDetail.Flags, Is.Empty);
        }
    }

    [Test]
    public void Does_Not_Apply_Rules_During_Mbox_Import()
    {
        var database = this.CreateArchive();
        var flags = new ArchiveFlagStore(database);
        var hausId = flags.Create("Haus")!.Value;
        var rules = new ArchiveRuleStore(database);
        rules.Create(new FlagRuleInput(
            "Chef",
            null,
            hausId,
            true,
            [new RuleConditionInput(RuleField.Sender, RuleOperator.AddressOrDomain, "chef@example.com")]));
        using (var connection = database.OpenConnection())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "INSERT INTO accounts (id, display_name, account_type) VALUES (2, 'Archiv', 'archive');";
            command.ExecuteNonQuery();
        }

        var mbox = Path.Combine(this.directory.FullName, "Eingang");
        File.WriteAllBytes(mbox, Encoding.ASCII.GetBytes(
            "From - Mon Jan 01 00:00:00 2024\r\n" +
            "From: Chef <chef@example.com>\r\nSubject: Rechnung\r\n\r\nText\r\n"));
        Assert.That(new MboxImporter(database).Import(2, mbox), Is.EqualTo(1));

        var archive = new ArchiveQueries(database);
        var detail = archive.GetMessage(archive.ListMessages(new ArchiveListQuery()).Messages.Single().Id)!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(detail.Flags, Is.EqualTo(new[] { "Eingang" }));
            Assert.That(archive.GetFlags().Single(flag => flag.Name == "Haus").Count, Is.Zero);
        }
    }

    [Test]
    public void Manually_Executes_A_Disabled_Rule_Within_The_Account([Values] bool targetTrash)
    {
        var database = this.CreateArchive();
        using var connection = database.OpenConnection();
        var first = new Pop3ArchiveWriter(connection, "first", "Privat");
        var other = new Pop3ArchiveWriter(connection, "other", "Arbeit");
        var archive = new ArchiveQueries(database);
        var flag = new ArchiveFlagStore(database).Create("Rechnungen");
        var mime = CreateMime("Rechnung März", "Chef <chef@example.com>", "Team <team@firma.de>");
        first.SaveMessage(mime, "match", DateTimeOffset.UtcNow, CancellationToken.None);
        other.SaveMessage(mime, "other", DateTimeOffset.UtcNow, CancellationToken.None);
        first.SaveMessage(
            CreateMime("Rechnung April", "Chef <chef@example.com>", "Team <team@firma.de>"),
            "trash",
            DateTimeOffset.UtcNow,
            CancellationToken.None);

        var firstAccount = archive.GetAccounts().Single(account => account.DisplayName == "Privat");
        var existing = archive.ListMessages(new ArchiveListQuery()).Messages;
        var matching = existing.Single(message => message.Subject == "Rechnung März" &&
            GetAccountId(database, message.Id) == firstAccount.Id);
        var alreadyTrashed = existing.Single(message => message.Subject == "Rechnung April");
        Assert.That(archive.MoveToTrash(alreadyTrashed.Id), Is.True);

        var rules = new ArchiveRuleStore(database);
        var rule = rules.Create(new FlagRuleInput(
            "Rechnungen",
            firstAccount.Id,
            targetTrash ? null : flag,
            false,
            [
                new RuleConditionInput(RuleField.Subject, RuleOperator.StartsWith, "rechnung"),
                new RuleConditionInput(RuleField.Recipient, RuleOperator.AddressOrDomain, "TEAM@firma.de")
            ],
            TargetTrash: targetTrash)).Rule!;

        Assert.That(rules.Execute(rule.Id, CancellationToken.None), Is.EqualTo(1));
        Assert.That(rules.Execute(rule.Id, CancellationToken.None), Is.Zero);
        Assert.That(rules.Execute(long.MaxValue, CancellationToken.None), Is.Null);
        var detail = archive.GetMessage(matching.Id)!;
        var otherId = existing.Single(message => message.Id != matching.Id && message.Id != alreadyTrashed.Id).Id;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(detail.IsTrashed, Is.EqualTo(targetTrash));
            Assert.That(detail.Flags, Is.EqualTo(targetTrash ? Array.Empty<string>() : new[] { "Rechnungen" }));
            Assert.That(archive.GetMessage(otherId)!.IsTrashed, Is.False);
            Assert.That(archive.GetMessage(otherId)!.Flags, Is.Empty);
            Assert.That(archive.GetMessage(alreadyTrashed.Id)!.Flags, Is.Empty);
            Assert.That(rules.GetAll().Single().IsEnabled, Is.False);
        }
    }

    [Test]
    public void Manually_Marks_Existing_Matches_As_Read_And_Counts_Each_Message_Once([Values] bool assignFlag)
    {
        var database = this.CreateArchive();
        using var connection = database.OpenConnection();
        var writer = new Pop3ArchiveWriter(connection, "key", "Privat");
        var archive = new ArchiveQueries(database);
        var target = new ArchiveFlagStore(database).Create("Newsletter");
        foreach (var subject in new[] { "Angebot zugeordnet", "Angebot neu", "Rechnung" })
        {
            writer.SaveMessage(
                CreateMime(subject, "chef@example.com", "team@firma.de"),
                subject,
                DateTimeOffset.UtcNow,
                CancellationToken.None);
        }

        var messages = archive.ListMessages(new ArchiveListQuery()).Messages;
        var alreadyAssigned = messages.Single(message => message.Subject == "Angebot zugeordnet");
        Assert.That(archive.AssignFlag(alreadyAssigned.Id, "Newsletter"), Is.True);

        var rules = new ArchiveRuleStore(database);
        var rule = rules.Create(new FlagRuleInput(
            "Angebote",
            null,
            assignFlag ? target : null,
            false,
            [new RuleConditionInput(RuleField.Subject, RuleOperator.StartsWith, "Angebot")],
            MarkAsRead: true)).Rule!;

        Assert.That(rules.Execute(rule.Id, CancellationToken.None), Is.EqualTo(2));
        Assert.That(rules.Execute(rule.Id, CancellationToken.None), Is.Zero);
        var updated = archive.ListMessages(new ArchiveListQuery()).Messages;
        var newlyMatched = archive.GetMessage(updated.Single(message => message.Subject == "Angebot neu").Id)!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(newlyMatched.Flags, Is.EqualTo(assignFlag ? new[] { "Newsletter" } : Array.Empty<string>()));
            Assert.That(updated.Where(message => message.IsRead).Select(message => message.Subject),
                Is.EquivalentTo(new[] { "Angebot neu", "Angebot zugeordnet" }));
            Assert.That(rules.GetAll().Single().MarkAsRead, Is.True);
            Assert.That(archive.ListMessages(new ArchiveListQuery { Trash = true }).Messages, Is.Empty);
        }
    }

    [Test]
    public void Applies_Read_Only_Rules_To_New_Pop3_Mail()
    {
        var database = this.CreateArchive();
        using var connection = database.OpenConnection();
        var writer = new Pop3ArchiveWriter(connection, "key", "Privat");
        var rules = new ArchiveRuleStore(database);
        var input = new FlagRuleInput(
            "Newsletter",
            null,
            null,
            false,
            [new RuleConditionInput(RuleField.Subject, RuleOperator.Contains, "Angebot")],
            MarkAsRead: true);

        var rule = rules.Create(input).Rule!;
        writer.SaveMessage(
            CreateMime("Angebot deaktiviert", "chef@example.com", "team@firma.de"),
            "before",
            DateTimeOffset.UtcNow,
            CancellationToken.None);

        Assert.That(rules.Update(rule.Id, input with { IsEnabled = true }).Status, Is.EqualTo(FlagRuleSaveStatus.Saved));
        writer.SaveMessage(
            CreateMime("Angebot aktiviert", "chef@example.com", "team@firma.de"),
            "after",
            DateTimeOffset.UtcNow,
            CancellationToken.None);

        var archive = new ArchiveQueries(database);
        var inbox = archive.GetFlags().Single(flag => flag.Name == ArchiveFlagName.Inbox);
        var messages = archive.ListMessages(new ArchiveListQuery()).Messages;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(messages.Where(message => message.IsRead).Select(message => message.Subject),
                Is.EqualTo(new[] { "Angebot aktiviert" }));
            Assert.That(inbox.Count, Is.EqualTo(2));
            Assert.That(inbox.UnreadCount, Is.EqualTo(1));
        }
    }

    [Test]
    public void Moves_New_Matching_Pop3_Mail_To_Trash_And_Keeps_Other_Matching_Flags()
    {
        var database = this.CreateArchive();
        using var connection = database.OpenConnection();
        var writer = new Pop3ArchiveWriter(connection, "key", "Privat");
        var flags = new ArchiveFlagStore(database);
        var target = flags.Create("Newsletter");
        var rules = new ArchiveRuleStore(database);
        var conditions = new[] { new RuleConditionInput(RuleField.Subject, RuleOperator.Contains, "Angebot") };
        var trashRule = new FlagRuleInput(
            "Angebote",
            null,
            null,
            true,
            conditions,
            TargetTrash: true,
            MarkAsRead: true);

        Assert.That(rules.Create(trashRule).Rule?.TargetFlagName, Is.EqualTo("Papierkorb"));
        Assert.That(rules.Create(trashRule with
        {
            Name = "Newsletter",
            TargetFlagId = target,
            TargetTrash = false,
            MarkAsRead = false
        }).Rule, Is.Not.Null);
        writer.SaveMessage(
            CreateMime("Angebot", "Chef <chef@example.com>", "Team <team@firma.de>"),
            "matching",
            DateTimeOffset.UtcNow,
            CancellationToken.None);

        var archive = new ArchiveQueries(database);
        var message = archive.ListMessages(new ArchiveListQuery { Trash = true }).Messages.Single();
        var detail = archive.GetMessage(message.Id)!;
        Assert.That(detail.Flags, Is.EqualTo(new[] { "Newsletter" }));
        Assert.That(message.IsRead, Is.True);
        Assert.That(archive.GetOriginal(message.Id), Is.Not.Empty);
    }

    private ArchiveDatabase CreateArchive()
    {
        var database = new ArchiveDatabase(Path.Combine(this.directory.FullName, "archive.sqlite"));
        using var connection = database.OpenConnection();
        return database;
    }

    private static long GetAccountId(ArchiveDatabase database, long messageId)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT account_id FROM messages WHERE id = $id;";
        command.Parameters.AddWithValue("$id", messageId);
        return (long)command.ExecuteScalar()!;
    }

    private static byte[] CreateMime(string subject, string from, string to)
    {
        using var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(from));
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = "Inhalt" };
        using var stream = new MemoryStream();
        message.WriteTo(stream);
        return stream.ToArray();
    }
}
