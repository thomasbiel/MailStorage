using Microsoft.Data.Sqlite;
using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class ArchiveFlagStoreTests
{
    [Test]
    public void Migrates_And_Manages_Flags_Without_Removing_Original_Mail()
    {
        var directory = Directory.CreateTempSubdirectory("mailstorage-flag-test-");
        try
        {
            var path = Path.Combine(directory.FullName, "archive.sqlite");
            CreatePreviousArchive(path);
            var database = new ArchiveDatabase(path);
            var archive = new ArchiveQueries(database);
            var flags = new ArchiveFlagStore(database);

            var folderFlag = archive.GetFlags().Single(flag => flag.Name == "Haus");
            var flagId = folderFlag.Id!.Value;
            Assert.That(archive.GetMessage(1)!.Flags, Is.EquivalentTo(new[] { "Haus", "Offen" }));
            Assert.That(archive.GetMessage(1)!.Message.SizeBytes, Is.EqualTo(3));
            Assert.That(flags.Create("haus"), Is.Null);
            Assert.That(flags.Rename(flagId, "Offen"), Is.EqualTo(ArchiveFlagUpdate.NameInUse));
            Assert.That(flags.Rename(flagId, "Zuhause"), Is.EqualTo(ArchiveFlagUpdate.Updated));
            Assert.That(archive.ListMessages(new ArchiveListQuery { Flag = "Zuhause" }).Total, Is.EqualTo(1));
            Assert.That(flags.Create("Reisen"), Is.Positive);
            Assert.That(archive.AssignFlag(1, "Reisen"), Is.True);

            Assert.That(flags.Delete(flagId), Is.True);
            using (var connection = database.OpenConnection())
            {
                var existingSourceId = new MboxArchiveWriter(connection, 1).RegisterSource("Haus");
                Assert.That(existingSourceId, Is.EqualTo(1));
            }

            Assert.That(archive.GetFlags().Any(flag => flag.Name is "Haus" or "Zuhause"), Is.False);
            Assert.That(archive.GetMessage(1)!.Flags, Is.EquivalentTo(new[] { "Offen", "Reisen" }));
            Assert.That(archive.GetOriginal(1), Is.EqualTo(new byte[] { 1, 2, 3 }));
        }
        finally
        {
            RemoveTestDirectory(directory);
        }
    }

    [Test]
    public void Persists_The_Flag_Order_And_Appends_New_Flags()
    {
        var directory = Directory.CreateTempSubdirectory("mailstorage-flag-order-");
        try
        {
            var path = Path.Combine(directory.FullName, "archive.sqlite");
            CreatePreviousArchive(path);
            var database = new ArchiveDatabase(path);
            var flags = new ArchiveFlagStore(database);
            var ids = new ArchiveQueries(database).GetFlags().Where(flag => !flag.IsTrash)
                .ToDictionary(flag => flag.Name, flag => flag.Id!.Value);

            Assert.That(flags.SaveOrder([ids["Inbox"], ids["Haus"], ids["Haus"]]), Is.False);
            Assert.That(flags.SaveOrder([ids["Offen"], ids["Haus"], ids["Inbox"]]), Is.True);
            Assert.That(flags.Create("Anfang"), Is.Positive);

            var reopened = new ArchiveQueries(new ArchiveDatabase(path));
            Assert.That(reopened.GetFlags().Select(flag => flag.Name),
                Is.EqualTo(new[] { "Offen", "Haus", "Inbox", "Anfang", "Papierkorb" }));
        }
        finally
        {
            RemoveTestDirectory(directory);
        }
    }

    [Test]
    public void Dissolves_Imported_And_Manual_Flags_Without_Duplicating_Or_Restoring_Mail()
    {
        var directory = Directory.CreateTempSubdirectory("mailstorage-flag-dissolve-");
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
            Assert.That(archive.AssignFlag(2, "Haus"), Is.True);
            Assert.That(archive.MoveToTrash(2), Is.True);
            var ids = archive.GetFlags().Where(flag => !flag.IsTrash).ToDictionary(flag => flag.Name, flag => flag.Id!.Value);
            var flags = new ArchiveFlagStore(database);

            Assert.That(flags.Dissolve(ids["Haus"], ids["Haus"]), Is.False);
            Assert.That(flags.Dissolve(ids["Haus"], ids["Offen"]), Is.True);
            Assert.That(flags.Dissolve(ids["Haus"], ids["Offen"]), Is.False);

            var imported = archive.GetMessage(1)!;
            var trashed = archive.GetMessage(2)!;
            using (var connection = database.OpenConnection())
            {
                Assert.That(new MboxArchiveWriter(connection, 1).RegisterSource("Haus"), Is.EqualTo(1));
            }

            using (Assert.EnterMultipleScope())
            {
                Assert.That(imported.Flags, Is.EqualTo(new[] { "Offen" }));
                Assert.That(trashed.Flags, Is.EqualTo(new[] { "Offen" }));
                Assert.That(trashed.IsTrashed, Is.True);
                Assert.That(archive.GetOriginal(1), Is.EqualTo(new byte[] { 1, 2, 3 }));
                Assert.That(archive.GetFlags().Select(flag => flag.Name), Is.EqualTo(new[] { "Inbox", "Offen", "Papierkorb" }));
            }
        }
        finally
        {
            RemoveTestDirectory(directory);
        }
    }

    [Test]
    public void Dissolves_Into_Trash_And_Preserves_Other_Flags_And_Original_Mail()
    {
        var directory = Directory.CreateTempSubdirectory("mailstorage-flag-trash-");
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
            Assert.That(archive.AssignFlag(2, "Haus"), Is.True);
            Assert.That(archive.AssignFlag(3, "Haus"), Is.True);
            Assert.That(archive.MoveToTrash(3), Is.True);
            var sourceId = archive.GetFlags().Single(flag => flag.Name == "Haus").Id!.Value;
            var flags = new ArchiveFlagStore(database);
            Assert.That(flags.DissolveToTrash(sourceId), Is.True);
            Assert.That(flags.DissolveToTrash(sourceId), Is.False);

            using (var connection = database.OpenConnection())
            {
                Assert.That(new MboxArchiveWriter(connection, 1).RegisterSource("Haus"), Is.EqualTo(1));
            }

            using (Assert.EnterMultipleScope())
            {
                var trashed = archive.ListMessages(new ArchiveListQuery { Trash = true });
                Assert.That(trashed.Messages.Select(message => message.Id), Is.EquivalentTo(new[] { 1L, 2L, 3L }));
                Assert.That(archive.ListMessages(new ArchiveListQuery()).Messages.Single().Id, Is.EqualTo(4));
                Assert.That(archive.GetFlags().Select(flag => flag.Name), Is.EqualTo(new[] { "Inbox", "Offen", "Papierkorb" }));
                Assert.That(archive.GetMessage(1)!.Flags, Is.EqualTo(new[] { "Offen" }));
                Assert.That(archive.GetOriginal(1), Is.EqualTo(new byte[] { 1, 2, 3 }));
            }
        }
        finally
        {
            RemoveTestDirectory(directory);
        }
    }

    [Test]
    public void Inbox_Includes_Preexisting_And_Unflagged_Mail_And_Stays_Available()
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
                        (2, 1, randomblob(32), 'Ohne Flag', '', '', '2026-01-01', ''),
                        (3, 1, randomblob(32), 'Im Papierkorb', '', '', '2026-01-01', '');
                    """;

                command.ExecuteNonQuery();
            }

            var archive = new ArchiveQueries(database);
            Assert.That(archive.AssignFlag(1, ArchiveFlagName.Inbox), Is.True);
            Assert.That(archive.MoveToTrash(3), Is.True);
            var query = new ArchiveListQuery { Flag = ArchiveFlagName.Inbox };
            var flags = new ArchiveFlagStore(database);
            var inbox = archive.GetFlags().Single(flag => flag.Name == ArchiveFlagName.Inbox);
            var target = archive.GetFlags().Single(flag => flag.Name == "Offen");
            using (Assert.EnterMultipleScope())
            {
                Assert.That(inbox.Count, Is.EqualTo(2));
                Assert.That(inbox.UnreadCount, Is.EqualTo(2));
                Assert.That(archive.ListMessages(query).Messages.Select(message => message.Id),
                    Is.EquivalentTo(new[] { 1L, 2L }));
                Assert.That(flags.Delete(inbox.Id!.Value), Is.False);
                Assert.That(flags.DissolveToTrash(inbox.Id.Value), Is.False);
                Assert.That(flags.Dissolve(inbox.Id.Value, target.Id!.Value), Is.False);
                Assert.That(flags.Rename(inbox.Id.Value, "Anfang"), Is.EqualTo(ArchiveFlagUpdate.NotFound));
                Assert.That(archive.ListMessages(new ArchiveListQuery { Trash = true }).Total, Is.EqualTo(1));
            }

            Assert.That(archive.AssignFlag(2, "Offen"), Is.True);
            Assert.That(archive.ListMessages(query).Messages.Select(message => message.Id), Is.EqualTo(new[] { 1L }));
            Assert.That(archive.MarkRead(1), Is.True);
            var counts = archive.GetFlags().ToDictionary(flag => flag.Name, flag => (flag.UnreadCount, flag.Count));
            using (Assert.EnterMultipleScope())
            {
                Assert.That(counts[ArchiveFlagName.Inbox], Is.EqualTo((0L, 1L)));
                Assert.That(counts["Haus"], Is.EqualTo((0L, 1L)));
                Assert.That(counts["Offen"], Is.EqualTo((1L, 2L)));
                Assert.That(counts["Papierkorb"], Is.EqualTo((1L, 1L)));
            }

            Assert.That(archive.MarkUnread(1), Is.True);
            Assert.That(archive.MarkUnread(1), Is.True);
            Assert.That(archive.GetMessage(1)!.Message.IsRead, Is.False);
            Assert.That(archive.GetFlags().Single(flag => flag.Name == ArchiveFlagName.Inbox).UnreadCount, Is.EqualTo(1));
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
        var migrations = new[]
        {
            "001_Initial.sql",
            "002_ReceivedAt.sql",
            "003_MessageFlags.sql",
            "004_MessageReads.sql",
            "005_MessageTrash.sql"
        };

        foreach (var migration in migrations)
        {
            using var stream = typeof(ArchiveDatabase).Assembly.GetManifestResourceStream(
                $"MailStorage.Migrations.{migration}")!;

            using var reader = new StreamReader(stream);
            command.CommandText = reader.ReadToEnd();
            command.ExecuteNonQuery();
        }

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
}
