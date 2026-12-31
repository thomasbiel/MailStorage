using MimeKit;
using MimeKit.Utils;
using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class SentMessageArchiveTests
{
    private DirectoryInfo directory = null!;

    [SetUp]
    public void Create_Test_Directory()
    {
        this.directory = Directory.CreateTempSubdirectory("mailstorage-sent-");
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
    public void Archives_Sent_Mail_In_Sent_Folder_And_Shows_Recipient_Only_There()
    {
        var database = new ArchiveDatabase(Path.Combine(this.directory.FullName, "archive.sqlite"));
        var options = new Pop3ConnectionSettings
        {
            Host = "pop.example.test",
            UserName = "account@example.test"
        };
        var mime = CreateMime("Gesendete Mail", "account@example.test", "empfaenger@example.test");
        var sentId = new SentMessageArchive(database, options, new ArchiveChangeNotifier())
            .Save(mime, CancellationToken.None);
        using (var connection = database.OpenConnection())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                INSERT INTO messages (
                    account_id, content_fingerprint, subject, sender, recipients, archived_at, body_text
                )
                VALUES (1, randomblob(32), 'Eingang', 'absender@example.test', 'account@example.test', '2026-01-01', '');
                """;
            command.ExecuteNonQuery();
        }

        var archive = new ArchiveQueries(database);
        var sentMessages = archive.ListMessages(new ArchiveListQuery(), FolderType.Sent);
        var inboxMessages = archive.ListMessages(new ArchiveListQuery(), FolderType.Inbox);
        var detail = archive.GetMessage(sentId!.Value);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(sentId, Is.Not.Null);
            Assert.That(sentMessages.Messages.Single().Sender, Is.EqualTo("empfaenger@example.test"));
            Assert.That(inboxMessages.Messages.Single().Sender, Is.EqualTo("absender@example.test"));
            Assert.That(detail!.FolderType, Is.EqualTo(FolderType.Sent));
            Assert.That(detail.Message.Sender, Does.Contain("account@example.test"));
            Assert.That(archive.GetOriginal(sentId.Value), Is.EqualTo(mime));
            Assert.That(archive.GetFolders().Single(folder => folder.Type == FolderType.Sent).Count, Is.EqualTo(1));
        }
    }

    private static byte[] CreateMime(string subject, string from, string to)
    {
        using var message = new MimeMessage
        {
            Subject = subject,
            Date = DateTimeOffset.UtcNow,
            MessageId = MimeUtils.GenerateMessageId()
        };
        message.From.Add(MailboxAddress.Parse(from));
        message.To.Add(MailboxAddress.Parse(to));
        message.Body = new TextPart("plain") { Text = "Inhalt" };
        using var stream = new MemoryStream();
        message.WriteTo(stream);
        return stream.ToArray();
    }
}
