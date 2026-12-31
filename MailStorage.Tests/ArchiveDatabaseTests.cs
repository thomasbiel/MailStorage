using Microsoft.Data.Sqlite;
using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class ArchiveDatabaseTests
{
    private DirectoryInfo directory = null!;

    [SetUp]
    public void Create_Test_Directory()
    {
        this.directory = Directory.CreateTempSubdirectory("mailstorage-database-");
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
    public void Initializes_The_Complete_Schema_And_Seeds_System_Folders_Once()
    {
        var path = Path.Combine(this.directory.FullName, "mailstorage.sqlite");
        Assert.That(File.Exists(path), Is.False);

        var database = new ArchiveDatabase(path);
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT name FROM sqlite_schema WHERE type = 'table'
            AND name NOT GLOB 'message_search_*' AND name NOT GLOB 'sqlite_*';
            """;

        var tables = new List<string>();
        using (var rows = command.ExecuteReader())
        {
            while (rows.Read())
            {
                tables.Add(rows.GetString(0));
            }
        }

        var folders = new ArchiveQueries(database).GetFolders();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(tables, Is.EquivalentTo(
            [
                "accounts", "archive_folders", "messages", "message_raw", "pop3_message_uids",
                "message_reads", "mbox_sources", "message_mbox_sources", "message_search",
                "message_attachment_index", "message_attachments", "mail_rules", "mail_rule_conditions",
                "deleted_pop3_uids",
                "tags", "message_tags", "address_books", "contacts", "address_book_contacts",
                "mailing_lists", "mailing_list_members"
            ]));
            Assert.That(ReadScalar(command, "PRAGMA user_version;"), Is.EqualTo(20));
            Assert.That(ReadScalar(command, "PRAGMA foreign_keys;"), Is.EqualTo(1));
            Assert.That(ReadScalar(command, "PRAGMA auto_vacuum;"), Is.EqualTo(2));
            Assert.That(ReadScalar(command, "PRAGMA journal_mode;"), Is.EqualTo("wal"));
            Assert.That(ReadScalar(command, "PRAGMA foreign_key_check;"), Is.Null);
            Assert.That(ReadScalar(command, "SELECT COUNT(*) FROM accounts;"), Is.Zero);
            Assert.That(ReadScalar(command, "SELECT COUNT(*) FROM messages;"), Is.Zero);
            Assert.That(folders, Is.EqualTo(new[]
            {
                new ArchiveFolder(1, ArchiveFolderName.Inbox, 0, 0, FolderType.Inbox),
                new ArchiveFolder(3, ArchiveFolderName.Sent, 0, 0, FolderType.Sent),
                new ArchiveFolder(2, ArchiveFolderName.Trash, 0, 0, FolderType.Trash, 90)
            }));
            Assert.That(new ArchiveQueries(new ArchiveDatabase(path)).GetFolders(), Is.EqualTo(folders));
        }
    }

    [Test]
    public void Exposes_Server_Retention_And_Poll_Interval_For_Migrated_Pop3_Accounts()
    {
        var path = Path.Combine(this.directory.FullName, "mailstorage.sqlite");
        var database = new ArchiveDatabase(path);
        using (var connection = database.OpenConnection())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                ALTER TABLE accounts DROP COLUMN pop3_poll_interval_minutes;
                ALTER TABLE accounts DROP COLUMN pop3_retention_months;
                INSERT INTO accounts (display_name, account_type)
                VALUES ('POP3-Testkonto', 'pop3'), ('Archiv', 'archive');
                PRAGMA user_version = 17;
                """;

            command.ExecuteNonQuery();
        }

        var accounts = new ArchiveQueries(database).GetAccounts();
        using (Assert.EnterMultipleScope())
        {
            var pop3 = accounts.Single(account => account.AccountType == "pop3");
            var archive = accounts.Single(account => account.AccountType == "archive");
            Assert.That(pop3.Pop3RetentionMonths, Is.EqualTo(3));
            Assert.That(pop3.Pop3PollIntervalMinutes, Is.EqualTo(15));
            Assert.That(archive.Pop3RetentionMonths, Is.Null);
            Assert.That(archive.Pop3PollIntervalMinutes, Is.Null);
        }
    }

    [Test]
    public void Uses_Folder_Types_After_Names_Change()
    {
        var path = Path.Combine(this.directory.FullName, "mailstorage.sqlite");
        var database = new ArchiveDatabase(path);
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE archive_folders SET name = 'Posteingang' WHERE folder_type = 1;
            UPDATE archive_folders SET name = 'Deleted Items' WHERE folder_type = 3;
            UPDATE archive_folders SET name = 'Sent Items' WHERE folder_type = 2;
            INSERT INTO archive_folders (name) VALUES ('Inbox'), ('Papierkorb');
            INSERT INTO accounts (id, display_name, account_type) VALUES (1, 'Archiv', 'archive');
            INSERT INTO messages (id, account_id, content_fingerprint, subject, sender, recipients, archived_at, body_text)
            VALUES (1, 1, randomblob(32), 'Beispiel', '', '', '2026-01-01', '');
            """;

        command.ExecuteNonQuery();
        var archive = new ArchiveQueries(database);
        var inbox = archive.GetFolders().Single(folder => folder.Type == FolderType.Inbox);
        var trash = archive.GetFolders().Single(folder => folder.Type == FolderType.Trash);
        var sent = archive.GetFolders().Single(folder => folder.Type == FolderType.Sent);
        Assert.That(archive.GetMessage(1)!.FolderId, Is.EqualTo(inbox.Id));
        Assert.That(archive.ListMessages(new ArchiveListQuery(), FolderType.Inbox).Total, Is.EqualTo(1));
        Assert.That(archive.MoveToTrash(1), Is.True);
        Assert.That(archive.GetMessage(1)!.FolderId, Is.EqualTo(trash.Id));
        Assert.That(archive.ListMessages(new ArchiveListQuery()).Total, Is.Zero);
        Assert.That(archive.MoveToFolder(1, sent.Id), Is.True);
        Assert.That(archive.ListMessages(new ArchiveListQuery { FolderId = sent.Id }).Total, Is.EqualTo(1));
        Assert.That(new ArchiveFolderStore(database).Delete(sent.Id), Is.False);
        command.CommandText = "UPDATE archive_folders SET folder_type = 0 WHERE id = $id;";
        command.Parameters.AddWithValue("$id", trash.Id);
        Assert.That(() => command.ExecuteNonQuery(), Throws.TypeOf<SqliteException>());
    }

    private static object? ReadScalar(SqliteCommand command, string sql)
    {
        command.CommandText = sql;
        return command.ExecuteScalar();
    }
}
