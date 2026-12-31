using Microsoft.Data.Sqlite;
using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class ArchiveFolderStoreTests
{
    [Test]
    public void Migrates_Each_Message_And_Rule_To_Exactly_One_Folder_Where_Required()
    {
        var directory = Directory.CreateTempSubdirectory("mailstorage-folder-migration-");
        try
        {
            var path = Path.Combine(directory.FullName, "archive.sqlite");
            CreatePreviousArchive(path);
            using (var connection = new SqliteConnection($"Data Source={path};Foreign Keys=True;Pooling=False"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                ApplyMigrations(command,
                [
                    "006_ArchiveFlags.sql",
                    "007_FlagOrder.sql",
                    "008_MessageAttachments.sql",
                    "009_Inbox.sql",
                    "010_FlagRules.sql",
                    "011_RuleTrashTargets.sql",
                    "012_RuleReadAction.sql"
                ]);
                command.CommandText = """
                    INSERT INTO archive_flags (name) VALUES ('Reisen'), ('Papierkorb'), ('Papierkorb (Import)');
                    INSERT INTO messages (
                        id, account_id, content_fingerprint, subject, sender, recipients, archived_at, body_text
                    ) VALUES
                        (2, 1, randomblob(32), 'Im Papierkorb', '', '', '2026-01-01', ''),
                        (3, 1, randomblob(32), 'Zwei Quellen', '', '', '2026-01-01', ''),
                        (4, 1, randomblob(32), 'Inbox', '', '', '2026-01-01', ''),
                        (5, 1, randomblob(32), 'Importierter Papierkorb', '', '', '2026-01-01', '');
                    INSERT INTO mbox_sources (id, account_id, source_path, flag_name, flag_id)
                    SELECT 2, 1, 'Import/Papierkorb', name, id FROM archive_flags WHERE name = 'Papierkorb';
                    INSERT INTO message_mbox_sources (account_id, message_id, mbox_source_id)
                    VALUES (1, 3, 1), (1, 3, 2), (1, 5, 2);
                    INSERT INTO message_flag_assignments (account_id, message_id, flag_id)
                    SELECT 1, 1, id FROM archive_flags WHERE name = 'Reisen';
                    INSERT INTO message_flag_assignments (account_id, message_id, flag_id)
                    SELECT 1, 2, id FROM archive_flags WHERE name = 'Reisen';
                    INSERT INTO message_trash (message_id) VALUES (2);
                    INSERT INTO flag_rules (id, name, flag_id, mark_as_read, target_trash)
                    SELECT 1, 'Ordner', id, 0, 0 FROM archive_flags WHERE name = 'Papierkorb';
                    INSERT INTO flag_rules (id, name, mark_as_read, target_trash)
                    VALUES (2, 'Papierkorb', 1, 1), (3, 'Lesen', 1, 0);
                    INSERT INTO flag_rule_conditions (rule_id, sort_order, field, operator, value)
                    VALUES (1, 0, 'subject', 'contains', 'Test');
                    """;

                command.ExecuteNonQuery();
            }

            var database = new ArchiveDatabase(path);
            var archive = new ArchiveQueries(database);
            var rules = new ArchiveRuleStore(database).GetAll();
            using var migrated = database.OpenConnection();
            using var invariant = migrated.CreateCommand();
            invariant.CommandText = "UPDATE messages SET folder_id = NULL WHERE id = 1;";
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Enumerable.Range(1, 5).Select(id => archive.GetMessage(id)!.Folder),
                    Is.EqualTo(new[] { "Reisen", "Papierkorb", "Haus", "Inbox", "Papierkorb (Import 2)" }));
                Assert.That(archive.GetFolders().Sum(folder => folder.Count), Is.EqualTo(5));
                Assert.That(rules.Select(rule => rule.TargetFolderName),
                    Is.EqualTo(new string?[] { "Papierkorb (Import 2)", "Papierkorb", null }));
                Assert.That(rules.Select(rule => rule.MarkAsRead), Is.EqualTo(new[] { false, true, true }));
                Assert.That(rules[0].Conditions.Single().Value, Is.EqualTo("Test"));
                Assert.That(archive.ListMessages(new ArchiveListQuery { Search = "Quellen" }).Total, Is.EqualTo(1));
                Assert.That(() => invariant.ExecuteNonQuery(), Throws.TypeOf<SqliteException>());
            }
        }
        finally
        {
            RemoveTestDirectory(directory);
        }
    }

    [Test]
    public void Migrates_And_Manages_Folders_Without_Removing_Original_Mail()
    {
        var directory = Directory.CreateTempSubdirectory("mailstorage-folder-test-");
        try
        {
            var path = Path.Combine(directory.FullName, "archive.sqlite");
            CreatePreviousArchive(path);
            var database = new ArchiveDatabase(path);
            var archive = new ArchiveQueries(database);
            var folders = new ArchiveFolderStore(database);

            var sourceFolder = archive.GetFolders().Single(folder => folder.Name == "Haus");
            var folderId = sourceFolder.Id;
            Assert.That(archive.GetMessage(1)!.Folder, Is.EqualTo("Offen"));
            Assert.That(archive.MoveToFolder(1, folderId), Is.True);
            Assert.That(archive.GetMessage(1)!.Message.SizeBytes, Is.EqualTo(3));
            Assert.That(folders.Create("haus"), Is.Null);
            Assert.That(folders.Rename(folderId, "Offen"), Is.EqualTo(ArchiveFolderUpdate.NameInUse));
            Assert.That(folders.Rename(folderId, "Zuhause"), Is.EqualTo(ArchiveFolderUpdate.Updated));
            Assert.That(archive.ListMessages(new ArchiveListQuery { Folder = "Zuhause" }).Total, Is.EqualTo(1));
            var reisenId = folders.Create("Reisen");
            Assert.That(reisenId, Is.Positive);
            Assert.That(archive.MoveToFolder(1, reisenId!.Value), Is.True);
            Assert.That(archive.ListMessages(new ArchiveListQuery { Folder = "Zuhause" }).Total, Is.Zero);

            Assert.That(folders.Delete(folderId), Is.True);
            using (var connection = database.OpenConnection())
            {
                var existingSourceId = new MboxArchiveWriter(connection, 1).RegisterSource("Haus");
                Assert.That(existingSourceId, Is.EqualTo(1));
            }

            Assert.That(archive.GetFolders().Any(folder => folder.Name is "Haus" or "Zuhause"), Is.False);
            Assert.That(archive.GetMessage(1)!.Folder, Is.EqualTo("Reisen"));
            Assert.That(archive.GetOriginal(1), Is.EqualTo(new byte[] { 1, 2, 3 }));
        }
        finally
        {
            RemoveTestDirectory(directory);
        }
    }

    [Test]
    public void Persists_The_Folder_Order_And_Appends_New_Folders()
    {
        var directory = Directory.CreateTempSubdirectory("mailstorage-folder-order-");
        try
        {
            var path = Path.Combine(directory.FullName, "archive.sqlite");
            CreatePreviousArchive(path);
            var database = new ArchiveDatabase(path);
            var folders = new ArchiveFolderStore(database);
            var ids = new ArchiveQueries(database).GetFolders().Where(folder => folder.Type != FolderType.Trash)
                .ToDictionary(folder => folder.Name, folder => folder.Id);

            Assert.That(folders.SaveOrder([ids["Inbox"], ids["Haus"], ids["Haus"]]), Is.False);
            Assert.That(folders.SaveOrder([ids["Offen"], ids["Haus"], ids["Inbox"], ids["Gesendet"]]), Is.True);
            Assert.That(folders.Create("Anfang"), Is.Positive);

            var reopened = new ArchiveQueries(new ArchiveDatabase(path));
            Assert.That(reopened.GetFolders().Select(folder => folder.Name),
                Is.EqualTo(new[] { "Offen", "Haus", "Inbox", "Gesendet", "Anfang", "Papierkorb" }));
        }
        finally
        {
            RemoveTestDirectory(directory);
        }
    }

    [Test]
    public void Dissolves_Imported_And_Manual_Folders_Without_Duplicating_Or_Restoring_Mail()
    {
        var directory = Directory.CreateTempSubdirectory("mailstorage-folder-dissolve-");
        try
        {
            var path = Path.Combine(directory.FullName, "archive.sqlite");
            CreatePreviousArchive(path);
            var database = new ArchiveDatabase(path);
            using (var connection = database.OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    INSERT INTO messages (
                        id, account_id, content_fingerprint, subject, sender, recipients, archived_at, body_text
                    )
                    VALUES (2, 1, randomblob(32), 'Zweite Mail', '', '', '2026-01-01', '');
                    """;

                command.ExecuteNonQuery();
            }

            var archive = new ArchiveQueries(database);
            var ids = archive.GetFolders().ToDictionary(folder => folder.Name, folder => folder.Id);
            Assert.That(archive.MoveToFolder(2, ids["Haus"]), Is.True);
            Assert.That(archive.MoveToTrash(2), Is.True);
            Assert.That(archive.MoveToFolder(1, ids["Haus"]), Is.True);
            var folders = new ArchiveFolderStore(database);

            Assert.That(folders.Dissolve(ids["Haus"], ids["Haus"]), Is.False);
            Assert.That(folders.Dissolve(ids["Haus"], ids["Offen"]), Is.True);
            Assert.That(folders.Dissolve(ids["Haus"], ids["Offen"]), Is.False);

            var imported = archive.GetMessage(1)!;
            var trashed = archive.GetMessage(2)!;
            using (var connection = database.OpenConnection())
            {
                Assert.That(new MboxArchiveWriter(connection, 1).RegisterSource("Haus"), Is.EqualTo(1));
            }

            using (Assert.EnterMultipleScope())
            {
                Assert.That(imported.Folder, Is.EqualTo("Offen"));
                Assert.That(trashed.Folder, Is.EqualTo(ArchiveFolderName.Trash));
                Assert.That(archive.GetOriginal(1), Is.EqualTo(new byte[] { 1, 2, 3 }));
                Assert.That(archive.GetFolders().Select(folder => folder.Name), Is.EqualTo(new[] { "Inbox", "Offen", "Gesendet", "Papierkorb" }));
            }
        }
        finally
        {
            RemoveTestDirectory(directory);
        }
    }

    [Test]
    public void Dissolves_Into_Trash_And_Preserves_Other_Mails()
    {
        var directory = Directory.CreateTempSubdirectory("mailstorage-folder-trash-");
        try
        {
            var path = Path.Combine(directory.FullName, "archive.sqlite");
            CreatePreviousArchive(path);
            var database = new ArchiveDatabase(path);
            using (var connection = database.OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    INSERT INTO messages (
                        id, account_id, content_fingerprint, subject, sender, recipients, archived_at, body_text
                    ) VALUES
                        (2, 1, randomblob(32), 'Manuell zugeordnet', '', '', '2026-01-01', ''),
                        (3, 1, randomblob(32), 'Bereits im Papierkorb', '', '', '2026-01-01', ''),
                        (4, 1, randomblob(32), 'Andere Mail', '', '', '2026-01-01', '');
                    """;

                command.ExecuteNonQuery();
            }

            var archive = new ArchiveQueries(database);
            var sourceId = archive.GetFolders().Single(folder => folder.Name == "Haus").Id;
            Assert.That(archive.MoveToFolder(2, sourceId), Is.True);
            Assert.That(archive.MoveToFolder(3, sourceId), Is.True);
            Assert.That(archive.MoveToTrash(3), Is.True);
            var trashId = archive.GetFolders().Single(folder => folder.Type == FolderType.Trash).Id;
            var folders = new ArchiveFolderStore(database);
            Assert.That(folders.Dissolve(sourceId, trashId), Is.True);
            Assert.That(folders.Dissolve(sourceId, trashId), Is.False);

            using (var connection = database.OpenConnection())
            {
                Assert.That(new MboxArchiveWriter(connection, 1).RegisterSource("Haus"), Is.EqualTo(1));
            }

            using (Assert.EnterMultipleScope())
            {
                var trashed = archive.ListMessages(new ArchiveListQuery { Folder = ArchiveFolderName.Trash });
                Assert.That(trashed.Messages.Select(message => message.Id), Is.EquivalentTo(new[] { 2L, 3L }));
                Assert.That(archive.ListMessages(new ArchiveListQuery()).Messages.Select(message => message.Id), Is.EquivalentTo(new[] { 1L, 4L }));
                Assert.That(archive.GetFolders().Select(folder => folder.Name), Is.EqualTo(new[] { "Inbox", "Offen", "Gesendet", "Papierkorb" }));
                Assert.That(archive.GetMessage(1)!.Folder, Is.EqualTo("Offen"));
                Assert.That(archive.GetOriginal(1), Is.EqualTo(new byte[] { 1, 2, 3 }));
            }
        }
        finally
        {
            RemoveTestDirectory(directory);
        }
    }

    [Test]
    public void Inbox_Contains_New_And_Moved_Mail_And_Cannot_Be_Removed()
    {
        var directory = Directory.CreateTempSubdirectory("mailstorage-inbox-");
        try
        {
            var path = Path.Combine(directory.FullName, "archive.sqlite");
            CreatePreviousArchive(path);
            var database = new ArchiveDatabase(path);
            using (var connection = database.OpenConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    INSERT INTO messages (
                        id, account_id, content_fingerprint, subject, sender, recipients, archived_at, body_text
                    ) VALUES
                        (2, 1, randomblob(32), 'Neu in der Inbox', '', '', '2026-01-01', ''),
                        (3, 1, randomblob(32), 'Im Papierkorb', '', '', '2026-01-01', '');
                    """;

                command.ExecuteNonQuery();
            }

            var archive = new ArchiveQueries(database);
            Assert.That(archive.MoveToTrash(3), Is.True);
            var query = new ArchiveListQuery { Folder = ArchiveFolderName.Inbox };
            var folders = new ArchiveFolderStore(database);
            var inbox = archive.GetFolders().Single(folder => folder.Type == FolderType.Inbox);
            Assert.That(archive.MoveToFolder(1, inbox.Id), Is.True);
            inbox = archive.GetFolders().Single(folder => folder.Id == inbox.Id);
            var target = archive.GetFolders().Single(folder => folder.Name == "Offen");
            using (Assert.EnterMultipleScope())
            {
                Assert.That(inbox.Count, Is.EqualTo(2));
                Assert.That(inbox.UnreadCount, Is.EqualTo(2));
                Assert.That(archive.ListMessages(query).Messages.Select(message => message.Id),
                    Is.EquivalentTo(new[] { 1L, 2L }));
                Assert.That(folders.Delete(inbox.Id), Is.False);
                Assert.That(folders.Dissolve(inbox.Id, target.Id), Is.False);
                Assert.That(folders.Rename(inbox.Id, "Anfang"), Is.EqualTo(ArchiveFolderUpdate.NotFound));
                Assert.That(archive.ListMessages(new ArchiveListQuery { Folder = ArchiveFolderName.Trash }).Total, Is.EqualTo(1));
            }

            Assert.That(archive.MoveToFolder(2, target.Id), Is.True);
            Assert.That(archive.ListMessages(query).Messages.Select(message => message.Id), Is.EqualTo(new[] { 1L }));
            Assert.That(archive.MarkRead(1), Is.True);
            var counts = archive.GetFolders().ToDictionary(folder => folder.Name, folder => (folder.UnreadCount, folder.Count));
            using (Assert.EnterMultipleScope())
            {
                Assert.That(counts[ArchiveFolderName.Inbox], Is.EqualTo((0L, 1L)));
                Assert.That(counts["Haus"], Is.EqualTo((0L, 0L)));
                Assert.That(counts["Offen"], Is.EqualTo((1L, 1L)));
                Assert.That(counts["Papierkorb"], Is.EqualTo((1L, 1L)));
            }

            Assert.That(archive.MarkUnread(1), Is.True);
            Assert.That(archive.MarkUnread(1), Is.True);
            Assert.That(archive.GetMessage(1)!.Message.IsRead, Is.False);
            Assert.That(archive.GetFolders().Single(folder => folder.Name == ArchiveFolderName.Inbox).UnreadCount, Is.EqualTo(1));
            Assert.That(archive.MarkUnread(long.MaxValue), Is.False);
        }
        finally
        {
            RemoveTestDirectory(directory);
        }
    }

    private static void RemoveTestDirectory(DirectoryInfo directory)
    {
        foreach (var file in directory.EnumerateFiles())
        {
            file.Delete();
        }

        directory.Delete();
    }

    private static void CreatePreviousArchive(string path)
    {
        var settings = new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true, Pooling = false };
        using var connection = new SqliteConnection(settings.ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        ApplyMigrations(command,
        [
            "001_Initial.sql",
            "002_ReceivedAt.sql",
            "003_MessageFlags.sql",
            "004_MessageReads.sql",
            "005_MessageTrash.sql"
        ]);

        command.CommandText = """
            INSERT INTO accounts (id, display_name, account_type) VALUES (1, 'Archiv', 'archive');
            INSERT INTO messages (id, account_id, content_fingerprint, subject, sender, recipients, archived_at, body_text)
            VALUES (1, 1, zeroblob(32), 'Test', 'Absender', '', '2026-01-01', '');
            INSERT INTO message_raw (account_id, message_id, mime) VALUES (1, 1, X'010203');
            INSERT INTO mbox_sources (id, account_id, source_path, flag_name) VALUES (1, 1, 'Haus', 'Haus');
            INSERT INTO message_mbox_sources (account_id, message_id, mbox_source_id) VALUES (1, 1, 1);
            INSERT INTO message_flag_assignments (account_id, message_id, flag_name) VALUES (1, 1, 'Offen');
            """;

        command.ExecuteNonQuery();
    }

    private static void ApplyMigrations(SqliteCommand command, IEnumerable<string> migrations)
    {
        foreach (var migration in migrations)
        {
            using var stream = typeof(ArchiveDatabase).Assembly.GetManifestResourceStream(
                $"MailStorage.Migrations.{migration}")!;

            using var reader = new StreamReader(stream);
            command.CommandText = reader.ReadToEnd();
            command.ExecuteNonQuery();
        }
    }
}
