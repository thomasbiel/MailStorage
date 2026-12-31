using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class ArchiveRetentionWorkerTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse(
        "2026-04-15T12:00:00Z",
        CultureInfo.InvariantCulture,
        DateTimeStyles.AssumeUniversal);
    private DirectoryInfo directory = null!;

    [SetUp]
    public void Create_Test_Directory()
    {
        this.directory = Directory.CreateTempSubdirectory("mailstorage-retention-");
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
    public void Applies_Folder_Retention_And_Trash_Default_Of_Three_Months()
    {
        var database = this.CreateArchive();
        var folders = new ArchiveQueries(database).GetFolders();
        var trash = folders.Single(folder => folder.Type == FolderType.Trash);
        var custom = new ArchiveFolderStore(database).Create("Kurzfristig")!.Value;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(trash.RetentionDays, Is.EqualTo(90));
            Assert.That(folders.Single(folder => folder.Type == FolderType.Inbox).RetentionDays, Is.Null);
            Assert.That(folders.Single(folder => folder.Type == FolderType.Sent).RetentionDays, Is.Null);
            Assert.That(new ArchiveFolderStore(database).SaveRetention(custom, 30), Is.True);
            Assert.That(new ArchiveFolderStore(database).SaveRetention(9999, 30), Is.False);
        }

        using var connection = database.OpenConnection();
        var inboxId = folders.Single(folder => folder.Type == FolderType.Inbox).Id;
        var trashOld = InsertMessage(connection, "Alt im Papierkorb", trash.Id, Now.AddDays(-91));
        var trashNew = InsertMessage(connection, "Neu im Papierkorb", trash.Id, Now.AddDays(-89));
        var customOld = InsertMessage(connection, "Alt im eigenen Ordner", custom, Now.AddDays(-31));
        var customNew = InsertMessage(connection, "Neu im eigenen Ordner", custom, Now.AddDays(-29));
        var customBoundary = InsertMessage(connection, "Genau an der Grenze", custom, Now.AddDays(-30));
        var customWithoutReceived = InsertMessage(
            connection,
            "Nur Maildatum",
            custom,
            receivedAt: null,
            messageDate: Now.AddDays(-40));
        var customWithoutDate = InsertMessage(
            connection,
            "Ohne Datum",
            custom,
            receivedAt: null,
            messageDate: null);
        var inboxOld = InsertMessage(connection, "Alt in der Inbox", inboxId, Now.AddDays(-400));
        InsertMessageRaw(connection, customOld);
        InsertRead(connection, customOld);
        InsertAttachment(connection, customOld);
        InsertPop3Uid(connection, customOld, "uid-old");

        var worker = new ArchiveRetentionWorker(
            database,
            NullLogger<ArchiveRetentionWorker>.Instance,
            new ArchiveChangeNotifier());
        var deleted = worker.Purge(Now, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(deleted, Is.EqualTo(3));
            Assert.That(ReadMessageIds(connection), Is.EquivalentTo(
                new[] { trashNew, customNew, customBoundary, customWithoutDate, inboxOld }));
            Assert.That(ReadCount(connection, "message_raw", customOld), Is.Zero);
            Assert.That(ReadCount(connection, "message_reads", customOld), Is.Zero);
            Assert.That(ReadCount(connection, "message_attachment_index", customOld), Is.Zero);
            Assert.That(ReadCount(connection, "message_attachments", customOld), Is.Zero);
            Assert.That(ReadCount(connection, "pop3_message_uids", customOld), Is.Zero);
            Assert.That(ReadScalar(connection,
                "SELECT COUNT(*) FROM deleted_pop3_uids WHERE account_id = 1 AND uidl = 'uid-old';"), Is.EqualTo(1L));
            Assert.That(ReadScalar(connection,
                "SELECT COUNT(*) FROM message_search WHERE message_search MATCH '\"Alt im eigenen Ordner\"';"), Is.Zero);
            Assert.That(new Pop3ArchiveWriter(connection, "key", "Privat").ContainsUid("uid-old"), Is.True);
            Assert.That(worker.Purge(Now, CancellationToken.None), Is.Zero);
        }
    }

    [Test]
    public void Clears_Retention_And_Deletes_Expired_Messages_In_Batches()
    {
        var database = this.CreateArchive();
        var archiveFolders = new ArchiveFolderStore(database);
        var folderId = archiveFolders.Create("Altbestand")!.Value;
        Assert.That(archiveFolders.SaveRetention(folderId, 1), Is.True);

        using var connection = database.OpenConnection();
        using (var transaction = connection.BeginTransaction())
        {
            for (var index = 0; index < 300; index++)
            {
                InsertMessage(
                    connection,
                    $"Alt {index}",
                    folderId,
                    Now.AddDays(-2),
                    transaction: transaction);
            }

            transaction.Commit();
        }

        var worker = new ArchiveRetentionWorker(
            database,
            NullLogger<ArchiveRetentionWorker>.Instance,
            new ArchiveChangeNotifier());
        Assert.That(worker.Purge(Now, CancellationToken.None), Is.EqualTo(300));
        Assert.That(ReadMessageIds(connection), Is.Empty);

        var retainedId = InsertMessage(connection, "Bleibt", folderId, Now.AddDays(-20));
        Assert.That(archiveFolders.SaveRetention(folderId, null), Is.True);
        Assert.That(worker.Purge(Now, CancellationToken.None), Is.Zero);
        Assert.That(ReadMessageIds(connection), Is.EqualTo(new[] { retainedId }));
        Assert.That(new ArchiveQueries(database).GetFolders().Single(folder => folder.Id == folderId).RetentionDays, Is.Null);
    }

    [Test]
    public void Reclaims_Free_Pages_Through_Incremental_Vacuum()
    {
        var database = this.CreateArchive();
        var folders = new ArchiveFolderStore(database);
        var folderId = folders.Create("Groß")!.Value;
        Assert.That(folders.SaveRetention(folderId, 1), Is.True);

        using var connection = database.OpenConnection();
        using (var transaction = connection.BeginTransaction())
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                WITH RECURSIVE numbers(value) AS (
                    SELECT 1 UNION ALL SELECT value + 1 FROM numbers WHERE value < 150
                )
                INSERT INTO messages (
                    account_id, content_fingerprint, subject, sender, recipients,
                    received_at, archived_at, body_text, folder_id
                )
                SELECT 1, randomblob(32), 'Alt ' || value, '', '',
                       $date, $archived, '', $folder
                FROM numbers;
                INSERT INTO message_raw (account_id, message_id, mime)
                SELECT 1, id, zeroblob(30000) FROM messages;
                """;
            command.Parameters.AddWithValue("$date", Now.AddDays(-5).ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$archived", Now.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$folder", folderId);
            command.ExecuteNonQuery();
            transaction.Commit();
        }

        var pagesBefore = ReadPragmaValue(connection, "page_count");
        var worker = new ArchiveRetentionWorker(
            database,
            NullLogger<ArchiveRetentionWorker>.Instance,
            new ArchiveChangeNotifier());
        Assert.That(worker.Purge(Now, CancellationToken.None), Is.EqualTo(150));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReadPragmaValue(connection, "auto_vacuum"), Is.EqualTo(2));
            Assert.That(ReadPragmaValue(connection, "page_count"), Is.LessThan(pagesBefore));
            Assert.That(ReadPragmaValue(connection, "freelist_count"), Is.Zero);
        }
    }

    [Test]
    public async Task Notifies_Subscribers_When_Expired_Messages_Are_Deleted()
    {
        var database = this.CreateArchive();
        var trash = new ArchiveQueries(database).GetFolders().Single(folder => folder.Type == FolderType.Trash);
        using var connection = database.OpenConnection();
        InsertMessage(connection, "Alt im Papierkorb", trash.Id, Now.AddDays(-91));
        var notifier = new ArchiveChangeNotifier();
        using var subscription = notifier.Subscribe();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var worker = new ArchiveRetentionWorker(
            database,
            NullLogger<ArchiveRetentionWorker>.Instance,
            notifier);

        Assert.That(worker.Purge(Now, timeout.Token), Is.EqualTo(1));
        await subscription.WaitForMessagesChangedAsync(timeout.Token);
    }

    [Test]
    public void Validates_Retention_Day_Limits()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(new ArchiveFolderRetention(null).IsValid(), Is.True);
            Assert.That(new ArchiveFolderRetention(1).IsValid(), Is.True);
            Assert.That(new ArchiveFolderRetention(ArchiveFolderRetention.MaxDays).IsValid(), Is.True);
            Assert.That(new ArchiveFolderRetention(0).IsValid(), Is.False);
            Assert.That(new ArchiveFolderRetention(-1).IsValid(), Is.False);
            Assert.That(new ArchiveFolderRetention(ArchiveFolderRetention.MaxDays + 1).IsValid(), Is.False);
        }
    }

    private ArchiveDatabase CreateArchive()
    {
        var database = new ArchiveDatabase(Path.Combine(this.directory.FullName, "archive.sqlite"));
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO accounts (id, display_name, account_type, pop3_mailbox_key)
            VALUES (1, 'Privat', 'pop3', 'key');
            """;
        command.ExecuteNonQuery();
        return database;
    }

    private static long InsertMessage(
        SqliteConnection connection,
        string subject,
        long folderId,
        DateTimeOffset? receivedAt,
        DateTimeOffset? messageDate = null,
        SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO messages (
                account_id, content_fingerprint, subject, sender, recipients,
                message_date, received_at, archived_at, body_text, folder_id
            )
            VALUES (1, randomblob(32), $subject, '', '', $date, $received, $archived, '', $folder)
            RETURNING id;
            """;

        command.Parameters.AddWithValue("$subject", subject);
        command.Parameters.AddWithValue("$date", FormatOrNull(messageDate));
        command.Parameters.AddWithValue("$received", FormatOrNull(receivedAt));
        command.Parameters.AddWithValue("$archived", Now.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$folder", folderId);
        return (long)command.ExecuteScalar()!;
    }

    private static void InsertMessageRaw(SqliteConnection connection, long messageId)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO message_raw (account_id, message_id, mime) VALUES (1, $message, X'0102');";
        command.Parameters.AddWithValue("$message", messageId);
        command.ExecuteNonQuery();
    }

    private static void InsertRead(SqliteConnection connection, long messageId)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO message_reads (message_id) VALUES ($message);";
        command.Parameters.AddWithValue("$message", messageId);
        command.ExecuteNonQuery();
    }

    private static void InsertAttachment(SqliteConnection connection, long messageId)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO message_attachment_index (message_id) VALUES ($message);
            INSERT INTO message_attachments (message_id, attachment_id, file_name)
            VALUES ($message, 1, 'Beispiel.txt');
            """;
        command.Parameters.AddWithValue("$message", messageId);
        command.ExecuteNonQuery();
    }

    private static void InsertPop3Uid(SqliteConnection connection, long messageId, string uidl)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO pop3_message_uids (account_id, uidl, message_id)
            VALUES (1, $uid, $message);
            """;
        command.Parameters.AddWithValue("$uid", uidl);
        command.Parameters.AddWithValue("$message", messageId);
        command.ExecuteNonQuery();
    }

    private static object FormatOrNull(DateTimeOffset? value)
    {
        return value is { } date
            ? date.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
            : DBNull.Value;
    }

    private static IReadOnlyList<long> ReadMessageIds(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id FROM messages ORDER BY id;";
        using var rows = command.ExecuteReader();
        var ids = new List<long>();
        while (rows.Read())
        {
            ids.Add(rows.GetInt64(0));
        }

        return ids;
    }

    private static long ReadCount(SqliteConnection connection, string table, long messageId)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {table} WHERE message_id = $message;";
        command.Parameters.AddWithValue("$message", messageId);
        return (long)command.ExecuteScalar()!;
    }

    private static object? ReadScalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    private static long ReadPragmaValue(SqliteConnection connection, string pragma)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA {pragma};";
        return (long)command.ExecuteScalar()!;
    }
}
