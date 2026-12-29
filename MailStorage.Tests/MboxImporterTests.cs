using System.Text;
using Microsoft.Data.Sqlite;
using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class MboxImporterTests
{
    private const string MboxOverride = "MAILSTORAGE_TEST_MBOX";
    private const string DefaultMbox = @"E:\Email\Inbox";
    private const string DatabaseName = "archive.sqlite";
    private const string HausFlag = "Haus";
    private const string SentFlag = "Sent";
    private const string ThunderbirdEnvelopePrefix = "From - ";
    private DirectoryInfo testDirectory = null!;

    [SetUp]
    public void Create_Test_Directory()
    {
        this.testDirectory = Directory.CreateTempSubdirectory("mailstorage-tests-");
    }

    [TearDown]
    public void Remove_Test_Files()
    {
        foreach (var file in this.testDirectory.EnumerateFiles())
        {
            file.Delete();
        }

        this.testDirectory.Delete();
    }

    [Test]
    public void Imports_Haus_Mbox_With_Folder_Flag_And_Reimports_Without_Duplicates()
    {
        var mboxPath = Environment.GetEnvironmentVariable(MboxOverride) ?? DefaultMbox;
        if (!File.Exists(mboxPath))
        {
            Assert.Ignore($"Mbox not found. Set {MboxOverride} to a copy of {DefaultMbox}.");
        }

        var expectedCount = File.ReadLines(mboxPath, Encoding.Latin1)
            .Count(line => line.StartsWith(ThunderbirdEnvelopePrefix, StringComparison.Ordinal));

        var (database, accountId) = this.CreateArchive();
        var importer = new MboxImporter(database);
        var imported = importer.Import(accountId, mboxPath);
        var reimported = importer.Import(accountId, mboxPath);
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*), COUNT(raw.mime), COUNT(CASE WHEN length(raw.mime) > 0 THEN 1 END)
            FROM message_mbox_sources AS link
            JOIN mbox_sources AS source ON source.account_id = link.account_id AND source.id = link.mbox_source_id
            LEFT JOIN message_raw AS raw ON raw.account_id = link.account_id AND raw.message_id = link.message_id
            WHERE source.flag_name = $flag AND source.source_path = $path;
            """;

        command.Parameters.AddWithValue("$flag", HausFlag);
        command.Parameters.AddWithValue("$path", Path.GetFullPath(mboxPath));
        using var rows = command.ExecuteReader();
        Assert.That(rows.Read(), Is.True);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(expectedCount, Is.Positive);
            Assert.That(imported, Is.EqualTo(expectedCount));
            Assert.That(reimported, Is.Zero);
            Assert.That(rows.GetInt64(0), Is.EqualTo(imported));
            Assert.That(rows.GetInt64(1), Is.EqualTo(imported));
            Assert.That(rows.GetInt64(2), Is.EqualTo(imported));
        }

        TestContext.Out.WriteLine($"Imported {imported} messages with flag {HausFlag}.");
    }

    [Test]
    public void Preserves_Raw_Mail_And_Assigns_Both_Source_Flags_To_One_Message()
    {
        var hausMbox = Path.Combine(this.testDirectory.FullName, HausFlag);
        var sentMbox = Path.Combine(this.testDirectory.FullName, SentFlag);
        const string storedMime = "Subject: Fenster\r\n\r\n>From a line in the body\r\n";
        const string envelope = "From - Mon Jan 01 00:00:00 2024\r\n";
        File.WriteAllText(hausMbox, envelope + storedMime + "\r\n", Encoding.ASCII);
        File.Copy(hausMbox, sentMbox);

        var (database, accountId) = this.CreateArchive();
        var importer = new MboxImporter(database);
        Assert.That(importer.Import(accountId, hausMbox), Is.EqualTo(1));
        Assert.That(importer.Import(accountId, sentMbox), Is.Zero);

        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT mime FROM message_raw;";
        var raw = (byte[])command.ExecuteScalar()!;
        command.CommandText = """
            SELECT source.flag_name
            FROM message_mbox_sources AS link
            JOIN mbox_sources AS source ON source.account_id = link.account_id AND source.id = link.mbox_source_id
            JOIN message_search ON message_search.rowid = link.message_id
            WHERE message_search MATCH 'Fenster'
            ORDER BY source.flag_name;
            """;

        var flags = new List<string>();
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            flags.Add(rows.GetString(0));
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(flags, Is.EqualTo([HausFlag, SentFlag]));
            Assert.That(Encoding.ASCII.GetString(raw), Is.EqualTo("Subject: Fenster\r\n\r\nFrom a line in the body\r\n"));
        }
    }

    private (ArchiveDatabase Database, long AccountId) CreateArchive()
    {
        var databasePath = Path.Combine(this.testDirectory.FullName, DatabaseName);
        var database = new ArchiveDatabase(databasePath);
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO accounts (display_name, account_type) VALUES ('Test', 'archive') RETURNING id;";
        return (database, (long)command.ExecuteScalar()!);
    }
}
