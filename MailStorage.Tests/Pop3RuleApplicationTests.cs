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
    public void Uses_The_First_Matching_Destination_When_Archiving_New_Pop3_Mail()
    {
        var database = this.CreateArchive();
        var folders = new ArchiveFolderStore(database);
        var hausId = folders.Create("Haus")!.Value;
        var chefId = folders.Create("Chef")!.Value;
        var offenId = folders.Create("Offen")!.Value;
        using var connection = database.OpenConnection();
        var writer = new Pop3ArchiveWriter(connection, "key", "Privat");
        var rules = new ArchiveRuleStore(database);
        rules.Create(new MailRuleInput(
            "Chef-Domain",
            null,
            hausId,
            true,
            [new RuleConditionInput(RuleField.Sender, RuleOperator.AddressOrDomain, "example.com")]));
        rules.Create(new MailRuleInput(
            "Rechnung",
            1,
            chefId,
            true,
            [new RuleConditionInput(RuleField.Subject, RuleOperator.StartsWith, "Rechnung")]));
        rules.Create(new MailRuleInput(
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
            Assert.That(detail.Folder, Is.EqualTo("Haus"));
        }
    }

    [Test]
    public void Ignores_Other_Account_Rules_And_Keeps_Folders_When_Rules_Change_Later()
    {
        var database = this.CreateArchive();
        var folders = new ArchiveFolderStore(database);
        var hausId = folders.Create("Haus")!.Value;
        var chefId = folders.Create("Chef")!.Value;
        using var connection = database.OpenConnection();
        var first = new Pop3ArchiveWriter(connection, "key-1", "Erstes Konto");
        var second = new Pop3ArchiveWriter(connection, "key-2", "Zweites Konto");
        var rules = new ArchiveRuleStore(database);
        var (_, firstAccountRule) = rules.Create(new MailRuleInput(
            "Chef",
            1,
            chefId,
            true,
            [new RuleConditionInput(RuleField.Sender, RuleOperator.AddressOrDomain, "chef@example.com")]));
        rules.Create(new MailRuleInput(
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
            Assert.That(firstDetail.Folder, Is.EqualTo("Chef"));
            Assert.That(secondDetail.Folder, Is.EqualTo(ArchiveFolderName.Inbox));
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
            Assert.That(oldDetail.Folder, Is.EqualTo("Chef"));
            Assert.That(newDetail.Folder, Is.EqualTo(ArchiveFolderName.Inbox));
        }
    }

    [Test]
    public void Does_Not_Apply_Rules_During_Mbox_Import()
    {
        var database = this.CreateArchive();
        var folders = new ArchiveFolderStore(database);
        var hausId = folders.Create("Haus")!.Value;
        var rules = new ArchiveRuleStore(database);
        rules.Create(new MailRuleInput(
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
            Assert.That(detail.Folder, Is.EqualTo("Eingang"));
            Assert.That(archive.GetFolders().Single(folder => folder.Name == "Haus").Count, Is.Zero);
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
        var folder = targetTrash
            ? archive.GetFolders().Single(candidate => candidate.Type == FolderType.Trash).Id
            : new ArchiveFolderStore(database).Create("Rechnungen");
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
        var rule = rules.Create(new MailRuleInput(
            "Rechnungen",
            firstAccount.Id,
            folder,
            false,
            [
                new RuleConditionInput(RuleField.Subject, RuleOperator.StartsWith, "rechnung"),
                new RuleConditionInput(RuleField.Recipient, RuleOperator.AddressOrDomain, "TEAM@firma.de")
            ])).Rule!;

        Assert.That(rules.Execute(rule.Id, CancellationToken.None), Is.EqualTo(1));
        Assert.That(rules.Execute(rule.Id, CancellationToken.None), Is.Zero);
        Assert.That(rules.Execute(long.MaxValue, CancellationToken.None), Is.Null);
        var detail = archive.GetMessage(matching.Id)!;
        var otherId = existing.Single(message => message.Id != matching.Id && message.Id != alreadyTrashed.Id).Id;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(detail.Folder, Is.EqualTo(targetTrash ? ArchiveFolderName.Trash : "Rechnungen"));
            Assert.That(archive.GetMessage(otherId)!.Folder, Is.EqualTo(ArchiveFolderName.Inbox));
            Assert.That(archive.GetMessage(alreadyTrashed.Id)!.Folder, Is.EqualTo(ArchiveFolderName.Trash));
            Assert.That(rules.GetAll().Single().IsEnabled, Is.False);
        }
    }

    [Test]
    public void Manually_Marks_Existing_Matches_As_Read_And_Counts_Each_Message_Once([Values] bool assignFolder)
    {
        var database = this.CreateArchive();
        using var connection = database.OpenConnection();
        var writer = new Pop3ArchiveWriter(connection, "key", "Privat");
        var archive = new ArchiveQueries(database);
        var target = new ArchiveFolderStore(database).Create("Newsletter");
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
        Assert.That(archive.MoveToFolder(alreadyAssigned.Id, target!.Value), Is.True);

        var rules = new ArchiveRuleStore(database);
        var rule = rules.Create(new MailRuleInput(
            "Angebote",
            null,
            assignFolder ? target : null,
            false,
            [new RuleConditionInput(RuleField.Subject, RuleOperator.StartsWith, "Angebot")],
            MarkAsRead: true)).Rule!;

        Assert.That(rules.Execute(rule.Id, CancellationToken.None), Is.EqualTo(2));
        Assert.That(rules.Execute(rule.Id, CancellationToken.None), Is.Zero);
        var updated = archive.ListMessages(new ArchiveListQuery()).Messages;
        var newlyMatched = archive.GetMessage(updated.Single(message => message.Subject == "Angebot neu").Id)!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(newlyMatched.Folder, Is.EqualTo(assignFolder ? "Newsletter" : ArchiveFolderName.Inbox));
            Assert.That(updated.Where(message => message.IsRead).Select(message => message.Subject),
                Is.EquivalentTo(new[] { "Angebot neu", "Angebot zugeordnet" }));
            Assert.That(rules.GetAll().Single().MarkAsRead, Is.True);
            Assert.That(archive.ListMessages(new ArchiveListQuery { Folder = ArchiveFolderName.Trash }).Messages, Is.Empty);
        }
    }

    [Test]
    public void Applies_Read_Only_Rules_To_New_Pop3_Mail()
    {
        var database = this.CreateArchive();
        using var connection = database.OpenConnection();
        var writer = new Pop3ArchiveWriter(connection, "key", "Privat");
        var rules = new ArchiveRuleStore(database);
        var input = new MailRuleInput(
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

        Assert.That(rules.Update(rule.Id, input with { IsEnabled = true }).Status, Is.EqualTo(MailRuleSaveStatus.Saved));
        writer.SaveMessage(
            CreateMime("Angebot aktiviert", "chef@example.com", "team@firma.de"),
            "after",
            DateTimeOffset.UtcNow,
            CancellationToken.None);

        var archive = new ArchiveQueries(database);
        var inbox = archive.GetFolders().Single(folder => folder.Name == ArchiveFolderName.Inbox);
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
    public void Prioritizes_Trash_And_Combines_The_Read_Action()
    {
        var database = this.CreateArchive();
        using var connection = database.OpenConnection();
        var writer = new Pop3ArchiveWriter(connection, "key", "Privat");
        var folders = new ArchiveFolderStore(database);
        var target = folders.Create("Newsletter");
        var rules = new ArchiveRuleStore(database);
        var conditions = new[] { new RuleConditionInput(RuleField.Subject, RuleOperator.Contains, "Angebot") };
        var trash = new ArchiveQueries(database).GetFolders().Single(folder => folder.Type == FolderType.Trash);
        var trashRule = new MailRuleInput(
            "Angebote",
            null,
            trash.Id,
            true,
            conditions);

        Assert.That(rules.Create(trashRule with
        {
            Name = "Newsletter",
            TargetFolderId = target,
            MarkAsRead = true
        }).Rule, Is.Not.Null);
        Assert.That(rules.Create(trashRule).Rule?.TargetFolderName, Is.EqualTo(ArchiveFolderName.Trash));
        writer.SaveMessage(
            CreateMime("Angebot", "Chef <chef@example.com>", "Team <team@firma.de>"),
            "matching",
            DateTimeOffset.UtcNow,
            CancellationToken.None);

        var archive = new ArchiveQueries(database);
        var message = archive.ListMessages(new ArchiveListQuery { Folder = ArchiveFolderName.Trash }).Messages.Single();
        var detail = archive.GetMessage(message.Id)!;
        Assert.That(detail.Folder, Is.EqualTo(ArchiveFolderName.Trash));
        Assert.That(message.IsRead, Is.True);
        Assert.That(archive.GetOriginal(message.Id), Is.Not.Empty);
    }

    [Test]
    public void Reuses_Message_Addresses_And_Matches_Selected_Body_Text_In_Both_Rule_Paths()
    {
        const string sender = "Chef <chef@example.com>";
        const string recipients = "Team <team@example.com>, Büro <buero@example.com>";
        const string excerpt = "Referenz AB-12\nBitte ablegen";
        var database = this.CreateArchive();
        using var connection = database.OpenConnection();
        var writer = new Pop3ArchiveWriter(connection, "key", "Privat");
        var receivedAt = DateTimeOffset.UtcNow;
        writer.SaveMessage(
            CreateMime("Bestehend", sender, recipients, "Hinweis\r\n" + excerpt.ReplaceLineEndings("\r\n")),
            "existing",
            receivedAt,
            CancellationToken.None);

        writer.SaveMessage(
            CreateMime("Referenz AB-12", sender, recipients, "Anderer Text"),
            "other",
            receivedAt,
            CancellationToken.None);

        var archive = new ArchiveQueries(database);
        var existing = archive.ListMessages(new ArchiveListQuery()).Messages.Single(message => message.Subject == "Bestehend");
        var source = archive.GetRuleSource(existing.Id)!;
        var folders = new ArchiveFolderStore(database);
        var target = folders.Create("Ablage")!.Value;
        var rules = new ArchiveRuleStore(database);
        var input = new MailRuleInput(
            "Aus Mail erzeugt",
            null,
            target,
            true,
            [
                new RuleConditionInput(RuleField.Sender, RuleOperator.AddressOrDomain, source.SenderAddresses.Single()),
                new RuleConditionInput(RuleField.Recipient, RuleOperator.AddressOrDomain, "buero@example.com"),
                new RuleConditionInput(RuleField.Body, RuleOperator.Contains, excerpt)
            ]);

        var rule = rules.Create(input).Rule!;
        Assert.That(rules.Execute(rule.Id, CancellationToken.None), Is.EqualTo(1));
        writer.SaveMessage(
            CreateMime("Neu", sender, recipients, excerpt.ToUpperInvariant()),
            "new",
            receivedAt,
            CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(source.Subject, Is.EqualTo("Bestehend"));
            Assert.That(source.SenderAddresses, Is.EqualTo(new[] { "chef@example.com" }));
            Assert.That(source.RecipientAddresses, Is.EqualTo(new[] { "team@example.com", "buero@example.com" }));
            Assert.That(source.Body.ReplaceLineEndings("\n"), Does.Contain(excerpt));
            Assert.That(archive.GetRuleSource(long.MaxValue), Is.Null);
            Assert.That(archive.GetMessage(existing.Id)!.Message.IsRead, Is.False);
            Assert.That(archive.ListMessages(new ArchiveListQuery { FolderId = target }).Messages.Select(mail => mail.Subject),
                Is.EquivalentTo(new[] { "Bestehend", "Neu" }));
        }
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

    private static byte[] CreateMime(string subject, string from, string to, string body = "Inhalt")
    {
        using var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(from));
        message.To.AddRange(InternetAddressList.Parse(to));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = body };
        using var stream = new MemoryStream();
        message.WriteTo(stream);
        return stream.ToArray();
    }
}
