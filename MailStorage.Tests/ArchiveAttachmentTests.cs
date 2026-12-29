using System.IO.Compression;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using MimeKit;
using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class ArchiveAttachmentTests
{
    private DirectoryInfo directory = null!;

    [SetUp]
    public void Create_Test_Directory()
    {
        this.directory = Directory.CreateTempSubdirectory("mailstorage-attachments-");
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
    public void Indexes_Attachment_Names_During_Mbox_Import()
    {
        var mbox = Path.Combine(this.directory.FullName, "Beispiel");
        using (var stream = File.Create(mbox))
        using (var message = CreateMessage(CreateZip()))
        {
            stream.Write("From - Mon Jan 01 00:00:00 2024\r\n"u8);
            message.WriteTo(stream);
        }

        var database = this.CreateArchive();
        Assert.That(new MboxImporter(database).Import(1, mbox), Is.EqualTo(1));
        var detail = new ArchiveQueries(database).GetMessage(1)!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(detail.AttachmentsPending, Is.False);
            Assert.That(detail.Attachments.Select(file => file.Id), Is.EqualTo(new[] { 1, 2, 3 }));
            Assert.That(detail.Attachments.Select(file => file.Name),
                Is.EqualTo(new[] { "Archiv.zip", "archiv.ZIP", "Hinweise.txt" }));
        }
    }

    [Test]
    public void Indexes_Existing_Originals_Outside_The_Detail_Query()
    {
        using var buffer = new MemoryStream();
        using var message = CreateMessage(CreateZip());
        message.WriteTo(buffer);
        var original = buffer.ToArray();
        var database = this.CreateArchive();
        using (var connection = database.OpenConnection())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                INSERT INTO messages (id, account_id, content_fingerprint, subject, sender, recipients, archived_at, body_text)
                VALUES (1, 1, zeroblob(32), 'Altbestand', '', '', '2026-01-01', '');
                INSERT INTO message_raw (account_id, message_id, mime) VALUES (1, 1, $mime);
                """;

            command.Parameters.AddWithValue("$mime", original);
            command.ExecuteNonQuery();
        }

        var archive = new ArchiveQueries(database);
        var pending = archive.GetMessage(1)!;
        Assert.That(pending.AttachmentsPending, Is.True);
        Assert.That(pending.Attachments, Is.Empty);
        var indexer = new ArchiveAttachmentIndexer(database, NullLogger<ArchiveAttachmentIndexer>.Instance);
        Assert.That(indexer.IndexBatch(CancellationToken.None), Is.EqualTo(1));
        Assert.That(indexer.IndexBatch(CancellationToken.None), Is.Zero);

        var indexed = archive.GetMessage(1)!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(indexed.AttachmentsPending, Is.False);
            Assert.That(indexed.Attachments.Select(file => file.Name),
                Is.EqualTo(new[] { "Archiv.zip", "archiv.ZIP", "Hinweise.txt" }));
            Assert.That(archive.GetOriginal(1), Is.EqualTo(original));
        }
    }

    [Test]
    public async Task Writes_Zip_Attachments_Unchanged_With_Unique_File_Names()
    {
        var attachedZip = CreateZip();
        using var original = new MemoryStream();
        using (var message = CreateMessage(attachedZip))
        {
            message.WriteTo(original);
        }

        original.Position = 0;
        using var parsed = MimeAttachment.ReadMessage(original, CancellationToken.None)!;
        var attachments = MimeAttachment.List(parsed);
        using var singleFile = new MemoryStream();
        await attachments[0].WriteAsync(singleFile, CancellationToken.None);
        using var bundle = new MemoryStream();
        await ArchiveAttachmentEndpoints.WriteZipAsync(bundle, attachments, CancellationToken.None);
        bundle.Position = 0;
        using var archive = new ZipArchive(bundle, ZipArchiveMode.Read);
        using var archivedFile = archive.GetEntry("Archiv.zip")!.Open();
        using var bytes = new MemoryStream();
        await archivedFile.CopyToAsync(bytes);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(singleFile.ToArray(), Is.EqualTo(attachedZip));
            Assert.That(bytes.ToArray(), Is.EqualTo(attachedZip));
            Assert.That(archive.Entries.Select(entry => entry.FullName),
                Is.EqualTo(new[] { "Archiv.zip", "archiv (2).ZIP", "Hinweise.txt" }));
            Assert.That(attachments[0].PreviewContentType, Is.Null);
            Assert.That(attachments[2].PreviewContentType, Does.StartWith("text/plain; charset="));
        }
    }

    private ArchiveDatabase CreateArchive()
    {
        var database = new ArchiveDatabase(Path.Combine(this.directory.FullName, "archive.sqlite"));
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO accounts (id, display_name, account_type) VALUES (1, 'Archiv', 'archive');";
        command.ExecuteNonQuery();
        return database;
    }

    private static MimeMessage CreateMessage(byte[] zip)
    {
        return new MimeMessage
        {
            Subject = "Testnachricht",
            Body = new Multipart("mixed")
            {
                new TextPart("plain") { Text = "Nachrichtentext" },
                CreateFile("zip", "../Archiv.zip", zip),
                CreateFile("zip", "archiv.ZIP", zip),
                new TextPart("plain")
                {
                    ContentDisposition = new ContentDisposition(ContentDisposition.Attachment) { FileName = "Hinweise.txt" },
                    Text = "Anhangsvorschau"
                }
            }
        };
    }

    private static MimePart CreateFile(string subtype, string name, byte[] bytes)
    {
        return new MimePart("application", subtype)
        {
            Content = new MimeContent(new MemoryStream(bytes, writable: false)),
            ContentTransferEncoding = ContentEncoding.Base64,
            FileName = name
        };
    }

    private static byte[] CreateZip()
    {
        using var destination = new MemoryStream();
        using (var zip = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true))
        using (var file = zip.CreateEntry("Inhalt.txt").Open())
        {
            file.Write(Encoding.UTF8.GetBytes("Beispiel"));
        }

        return destination.ToArray();
    }
}
